using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ZTraceStudio.Psf;

public sealed class PsfEventFormatter
{
    private readonly PsfObjectTable _objects;
    private readonly int _wordWidth;

    public PsfEventFormatter(PsfObjectTable objects, int wordWidth)
    {
        _objects = objects;
        _wordWidth = wordWidth;
    }

    public string Format(PsfRecord record)
    {
        switch (record.Code)
        {
            case 0x001:
                return "TraceStart";
            case 0x003:
                if (record.Params.Length >= 2)
                {
                    string name = ReadString(record, 1);
                    return $"name 0x{record.Params[0]:X8} = \"{name}\"";
                }
                break;
            case 0x007:
                if (record.Params.Length >= 3)
                {
                    string name = ReadString(record, 2);
                    return $"ISR \"{name}\" prio {(int)(uint)record.Params[1]}";
                }
                break;
            case 0x010:
                if (record.Params.Length >= 3)
                {
                    string name = _objects.Resolve(record.Params[0]);
                    return $"thread \"{name}\" stack " +
                           $"{(uint)record.Params[1]} prio " +
                           $"{(int)(uint)record.Params[2]}";
                }
                break;
            case 0x030:
                if (record.Params.Length >= 1)
                    return $"ready({_objects.Resolve(record.Params[0])})";
                break;
            case 0x0EA:
                if (record.Params.Length >= 2)
                    return $"{_objects.Resolve(record.Params[0])} unused stack " +
                           $"{(uint)record.Params[1]}";
                break;
        }

        if (record.Code >= 0x90 && record.Code <= 0x97)
            return FormatUserEvent(record);

        if (!ZephyrEventTable.Events.TryGetValue(record.Code, out var ev))
            return $"event 0x{record.Code:X3}";

        var args = new List<string>();
        string returnValue = null;
        int available = Math.Min(record.ParamWordCount, ev.Params.Length);
        for (int i = 0; i < available; i++)
        {
            var spec = ev.Params[i];
            if (spec.Virtual) continue;

            if (spec.Type == PsfParamDataType.String)
            {
                string text = ReadString(record, i);
                if (spec.Use == PsfParamUsage.Return) returnValue = text;
                else args.Add(text);
                break;
            }

            ulong raw = record.Params[i];
            string value = FormatValue(spec, raw);
            switch (spec.Use)
            {
                case PsfParamUsage.Return:
                    returnValue = value;
                    break;
                case PsfParamUsage.StateAfter:
                case PsfParamUsage.Priority:
                    break;
                default:
                    args.Add(value);
                    break;
            }
        }

        string service = string.IsNullOrEmpty(ev.Service)
            ? ev.Text
            : ev.Service;
        var builder = new StringBuilder();
        builder.Append(service);
        if (args.Count > 0)
        {
            builder.Append('(');
            builder.Append(string.Join(", ", args));
            builder.Append(')');
        }
        if (returnValue != null)
        {
            builder.Append(" returned ");
            builder.Append(returnValue);
        }
        return builder.ToString();
    }

    private string FormatValue(ParamSpec spec, ulong raw)
    {
        switch (spec.Type)
        {
            case PsfParamDataType.Handle:
            case PsfParamDataType.StringHandle:
                return _objects.Resolve(raw);
            case PsfParamDataType.TimeoutInOsTicks:
            {
                int value = unchecked((int)(uint)raw);
                return value.ToString(CultureInfo.InvariantCulture);
            }
            case PsfParamDataType.Int32:
            case PsfParamDataType.NegInt32:
                return unchecked((int)(uint)raw).ToString(
                    CultureInfo.InvariantCulture);
            case PsfParamDataType.UInt32:
                return FormatWithSpec(spec.Format, (uint)raw);
            case PsfParamDataType.SpecialHandle:
                return "SystemHeap";
            case PsfParamDataType.IPv4Address:
            case PsfParamDataType.IPv4AddressNO:
            {
                uint v = (uint)raw;
                return $"{(v >> 24) & 0xFF}.{(v >> 16) & 0xFF}." +
                       $"{(v >> 8) & 0xFF}.{v & 0xFF}";
            }
            case PsfParamDataType.KnownObjectId:
                return $"known#{raw}";
            case PsfParamDataType.TimestampInOsTicks:
                return raw.ToString(CultureInfo.InvariantCulture);
            default:
                return raw.ToString(CultureInfo.InvariantCulture);
        }
    }

    private static string FormatWithSpec(string format, uint value)
    {
        if (string.IsNullOrEmpty(format)) return value.ToString(
            CultureInfo.InvariantCulture);
        try
        {
            return string.Format(CultureInfo.InvariantCulture, format, value);
        }
        catch
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }

    private string FormatUserEvent(PsfRecord record)
    {
        if (record.Params.Length < 2) return "user event";
        int printfArgs = record.Code <= 0x91 ? 0 : record.Code - 0x91;
        int formatWord = 1 + printfArgs;
        if (formatWord >= record.Params.Length)
            return $"user event 0x{record.Code:X2}";

        string format = ReadString(record, formatWord);
        string channel = _objects.Resolve(record.Params[0]);
        string text = format;
        for (int i = 0; i < printfArgs && i + 1 < formatWord; i++)
        {
            string value = unchecked((int)(uint)record.Params[i + 1])
                .ToString(CultureInfo.InvariantCulture);
            text = ReplaceNext(text, value);
        }
        return text.Length == 0 ? $"[{channel}]" : $"[{channel}] {text}";
    }

    private static string ReplaceNext(string format, string value)
    {
        int index = format.IndexOf('%');
        if (index < 0 || index + 1 >= format.Length) return format;
        char kind = format[index + 1];
        if (kind == '%') return format.Remove(index, 2).Insert(index, "%");
        if (kind == 'd' || kind == 'u' || kind == 'x' || kind == 'X' ||
            kind == 's')
        {
            return format.Remove(index, 2).Insert(index, value);
        }
        return format;
    }

    private string ReadString(PsfRecord record, int startWord)
    {
        if (startWord < 0 || startWord >= record.Params.Length) return "";
        var bytes = new List<byte>(record.ParamWordCount * _wordWidth);
        for (int i = startWord; i < record.Params.Length; i++)
        {
            ulong word = record.Params[i];
            for (int b = 0; b < _wordWidth; b++)
            {
                byte value = (byte)(word >> (8 * b));
                if (value == 0) return Encoding.UTF8.GetString(bytes.ToArray());
                bytes.Add(value);
            }
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }
}

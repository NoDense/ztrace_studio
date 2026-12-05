using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ZTraceStudio.Psf;

/// <summary>
/// Host-side printf formatter for PSF user events. TraceRecorder stores one
/// raw 32-bit word per printf argument, so integer/length modifiers are
/// applied to a 32-bit value. %f interprets the word as float32 (the
/// recorder's varargs ABI); %s resolves the word through the object table.
/// Unknown specifiers are emitted literally and still consume one argument,
/// keeping later conversions aligned.
/// </summary>
public static class UserEventPrintf
{
    // Trace data supplies the format string; cap conversion widths so a
    // malformed record cannot force a huge allocation or hang the UI.
    private const int MaxFieldSize = 4096;

    public static string Format(string format,
        IReadOnlyList<ulong> args, Func<ulong, string> resolveString,
        int wordWidth)
    {
        if (string.IsNullOrEmpty(format)) return "";
        var builder = new StringBuilder(format.Length + 16);
        int argIndex = 0;
        int i = 0;
        while (i < format.Length)
        {
            char c = format[i];
            if (c != '%')
            {
                builder.Append(c);
                i++;
                continue;
            }

            int start = i;
            i++;
            if (i >= format.Length)
            {
                builder.Append('%');
                break;
            }
            if (format[i] == '%')
            {
                builder.Append('%');
                i++;
                continue;
            }

            bool left = false;
            bool plus = false;
            bool space = false;
            bool alternate = false;
            bool zero = false;
            while (i < format.Length)
            {
                char flag = format[i];
                if (flag == '-') { left = true; i++; }
                else if (flag == '+') { plus = true; i++; }
                else if (flag == ' ') { space = true; i++; }
                else if (flag == '#') { alternate = true; i++; }
                else if (flag == '0') { zero = true; i++; }
                else break;
            }

            int width = 0;
            bool hasWidth = false;
            while (i < format.Length && char.IsDigit(format[i]))
            {
                width = Math.Min(MaxFieldSize,
                    width * 10 + (format[i] - '0'));
                hasWidth = true;
                i++;
            }
            if (i < format.Length && format[i] == '*')
            {
                // The recorder counts '*' as one argument for the whole
                // conversion, so this stays a single-argument conversion.
                hasWidth = true;
                width = 0;
                i++;
            }

            int precision = -1;
            if (i < format.Length && format[i] == '.')
            {
                i++;
                precision = 0;
                while (i < format.Length && char.IsDigit(format[i]))
                {
                    precision = Math.Min(MaxFieldSize,
                        precision * 10 + (format[i] - '0'));
                    i++;
                }
                if (i < format.Length && format[i] == '*') i++;
            }

            if (i < format.Length &&
                (format[i] == 'h' || format[i] == 'l' ||
                 format[i] == 'z' || format[i] == 'j' ||
                 format[i] == 't' || format[i] == 'L'))
            {
                char length = format[i];
                i++;
                if (i < format.Length && (length == 'h' || length == 'l') &&
                    format[i] == length)
                {
                    i++;
                }
            }

            if (i >= format.Length)
            {
                builder.Append(format, start, format.Length - start);
                break;
            }

            char spec = format[i];
            i++;
            if (spec == '%')
            {
                builder.Append('%');
                continue;
            }
            if (argIndex >= args.Count)
            {
                builder.Append(format, start, i - start);
                continue;
            }

            ulong raw = args[argIndex++];
            string formatted;
            switch (spec)
            {
                case 'd':
                case 'i':
                    formatted = FormatSigned(unchecked((int)(uint)raw),
                        width, hasWidth, precision, left, plus, space, zero);
                    break;
                case 'u':
                    formatted = FormatUnsigned(
                        ((uint)raw).ToString(CultureInfo.InvariantCulture),
                        "", width, hasWidth, precision, left, zero);
                    break;
                case 'o':
                {
                    string digits = Convert.ToString((long)(uint)raw, 8);
                    string prefix = alternate &&
                                    !digits.StartsWith("0",
                                        StringComparison.Ordinal)
                        ? "0"
                        : "";
                    formatted = FormatUnsigned(digits, prefix, width,
                        hasWidth, precision, left, zero);
                    break;
                }
                case 'x':
                case 'X':
                {
                    uint value = (uint)raw;
                    string digits = value.ToString(
                        spec == 'x' ? "x" : "X",
                        CultureInfo.InvariantCulture);
                    string prefix = alternate && value != 0
                        ? (spec == 'x' ? "0x" : "0X")
                        : "";
                    formatted = FormatUnsigned(digits, prefix, width,
                        hasWidth, precision, left, zero);
                    break;
                }
                case 'c':
                    formatted = Pad(((char)(raw & 0xFF)).ToString(),
                        width, hasWidth, left, false);
                    break;
                case 's':
                {
                    string text = resolveString?.Invoke(raw);
                    if (text == null)
                        text = raw.ToString(CultureInfo.InvariantCulture);
                    if (precision >= 0 && text.Length > precision)
                        text = text.Substring(0, precision);
                    formatted = Pad(text, width, hasWidth, left, false);
                    break;
                }
                case 'p':
                {
                    string digits = raw.ToString(
                        "X" + (wordWidth >= 8 ? 16 : 8),
                        CultureInfo.InvariantCulture);
                    formatted = FormatUnsigned(digits, "0x", width,
                        hasWidth, precision, left, zero);
                    break;
                }
                case 'f':
                case 'F':
                case 'e':
                case 'E':
                case 'g':
                case 'G':
                    formatted = FormatFloat(raw, spec, width, hasWidth,
                        precision, left, plus, space, zero);
                    break;
                default:
                    // Include the original conversion text so the caller can
                    // see what was not understood; the argument is consumed.
                    builder.Append(format, start, i - start);
                    continue;
            }
            builder.Append(formatted);
        }
        return builder.ToString();
    }

    private static string FormatSigned(int value, int width, bool hasWidth,
        int precision, bool left, bool plus, bool space, bool zero)
    {
        bool negative = value < 0;
        long magnitude = negative ? -(long)value : value;
        string digits = magnitude.ToString(CultureInfo.InvariantCulture);
        if (precision >= 0)
        {
            if (precision == 0 && magnitude == 0) digits = "";
            else if (digits.Length < precision)
                digits = new string('0', precision - digits.Length) + digits;
        }
        string sign = negative ? "-" : plus ? "+" : space ? " " : "";
        return PadNumber(sign, "", digits, width, hasWidth, left, zero,
            precision < 0);
    }

    private static string FormatUnsigned(string digits, string prefix,
        int width, bool hasWidth, int precision, bool left, bool zero)
    {
        if (precision >= 0)
        {
            if (precision == 0 && digits == "0") digits = "";
            else if (digits.Length < precision)
                digits = new string('0', precision - digits.Length) + digits;
        }
        return PadNumber("", prefix, digits, width, hasWidth, left, zero,
            precision < 0);
    }

    private static string PadNumber(string sign, string prefix,
        string digits, int width, bool hasWidth, bool left, bool zero,
        bool allowZeroPad)
    {
        string core = sign + prefix + digits;
        if (!hasWidth || core.Length >= width) return core;
        int pad = width - core.Length;
        if (left) return core + new string(' ', pad);
        if (zero && allowZeroPad)
            return sign + prefix + new string('0', pad) + digits;
        return new string(' ', pad) + core;
    }

    private static string FormatFloat(ulong raw, char spec, int width,
        bool hasWidth, int precision, bool left, bool plus, bool space,
        bool zero)
    {
        float value = BitConverter.ToSingle(
            BitConverter.GetBytes((uint)raw), 0);
        int digits = precision >= 0 ? precision : 6;
        string format;
        switch (spec)
        {
            case 'F':
                format = "F" + digits.ToString(
                    CultureInfo.InvariantCulture);
                break;
            case 'e':
                format = "e" + digits.ToString(
                    CultureInfo.InvariantCulture);
                break;
            case 'E':
                format = "E" + digits.ToString(
                    CultureInfo.InvariantCulture);
                break;
            case 'g':
                format = "G" + Math.Max(1, digits).ToString(
                    CultureInfo.InvariantCulture);
                break;
            case 'G':
                format = "G" + Math.Max(1, digits).ToString(
                    CultureInfo.InvariantCulture);
                break;
            default:
                format = "F" + digits.ToString(
                    CultureInfo.InvariantCulture);
                break;
        }

        string text = float.IsNaN(value)
            ? "nan"
            : float.IsPositiveInfinity(value)
                ? "inf"
                : float.IsNegativeInfinity(value)
                    ? "-inf"
                    : value.ToString(format, CultureInfo.InvariantCulture);
        string sign = "";
        if (text.StartsWith("-", StringComparison.Ordinal))
        {
            sign = "-";
            text = text.Substring(1);
        }
        else if (text.StartsWith("+", StringComparison.Ordinal))
        {
            sign = "+";
            text = text.Substring(1);
        }
        else if (plus)
        {
            sign = "+";
        }
        else if (space)
        {
            sign = " ";
        }
        return PadNumber(sign, "", text, width, hasWidth, left, zero, true);
    }

    private static string Pad(string text, int width, bool hasWidth,
        bool left, bool zero)
    {
        if (!hasWidth || text.Length >= width) return text;
        int pad = width - text.Length;
        if (left) return text + new string(' ', pad);
        return (zero ? new string('0', pad) : new string(' ', pad)) + text;
    }
}

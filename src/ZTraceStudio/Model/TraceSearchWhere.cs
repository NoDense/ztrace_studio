using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ZTraceStudio.Model;

/// <summary>
/// Fields accepted by the Finder's TQL-style "where" clause. Names are
/// resolved case-insensitively and may be prefixed with instance./event./
/// actor. (the prefix is ignored).
/// </summary>
internal enum TraceSearchWhereField
{
    Time,
    Start,
    End,
    Execution,
    Response,
    Fragments,
    Separation,
    Period,
    Index,
    Priority,
    Cpu,
    Actor,
    Text,
    EventKind,
}

/// <summary>
/// One candidate row for a where clause. Event rows set Text/EventKind;
/// instance rows set Instance. Fields that do not apply to a row make the
/// comparison fail (rather than accidentally passing an event through an
/// instance-only filter).
/// </summary>
internal readonly struct TraceSearchWhereRow
{
    public readonly TraceInstance Instance;
    public readonly TraceActor Actor;
    public readonly string ActorName;
    public readonly double Time;
    public readonly double EndTime;
    public readonly string Text;
    public readonly string EventKind;
    public readonly int? Cpu;

    public TraceSearchWhereRow(TraceInstance instance, TraceActor actor,
        string actorName, double time, double endTime, string text,
        string eventKind, int? cpu)
    {
        Instance = instance;
        Actor = actor;
        ActorName = actorName;
        Time = time;
        EndTime = endTime;
        Text = text;
        EventKind = eventKind;
        Cpu = cpu;
    }
}

/// <summary>
/// Parsed TQL "where" expression. Supports:
///   field op value [and|or ...]
///   field between value and value
///   ( expression )
/// Operators: = == != &lt; &lt;= &gt; &gt;= contains starts with ends with.
/// Numeric values accept ns/us/ms/s/ticks suffixes; time fields also accept
/// the Finder's human clock syntax (m:ss.fff.uuu).
/// </summary>
internal sealed class TraceSearchWhereClause
{
    private static readonly Dictionary<string, TraceSearchWhereField> Aliases =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["time"] = TraceSearchWhereField.Time,
            ["start"] = TraceSearchWhereField.Start,
            ["begin"] = TraceSearchWhereField.Start,
            ["end"] = TraceSearchWhereField.End,
            ["finish"] = TraceSearchWhereField.End,
            ["execution"] = TraceSearchWhereField.Execution,
            ["exec"] = TraceSearchWhereField.Execution,
            ["response"] = TraceSearchWhereField.Response,
            ["resp"] = TraceSearchWhereField.Response,
            ["fragments"] = TraceSearchWhereField.Fragments,
            ["fragmentation"] = TraceSearchWhereField.Fragments,
            ["frag"] = TraceSearchWhereField.Fragments,
            ["separation"] = TraceSearchWhereField.Separation,
            ["sep"] = TraceSearchWhereField.Separation,
            ["period"] = TraceSearchWhereField.Period,
            ["index"] = TraceSearchWhereField.Index,
            ["priority"] = TraceSearchWhereField.Priority,
            ["prio"] = TraceSearchWhereField.Priority,
            ["cpu"] = TraceSearchWhereField.Cpu,
            ["core"] = TraceSearchWhereField.Cpu,
            ["actor"] = TraceSearchWhereField.Actor,
            ["task"] = TraceSearchWhereField.Actor,
            ["thread"] = TraceSearchWhereField.Actor,
            ["text"] = TraceSearchWhereField.Text,
            ["event"] = TraceSearchWhereField.Text,
            ["message"] = TraceSearchWhereField.Text,
            ["kind"] = TraceSearchWhereField.EventKind,
            ["type"] = TraceSearchWhereField.EventKind,
        };

    private readonly WhereNode _root;
    private readonly HashSet<TraceSearchWhereField> _fields;

    private TraceSearchWhereClause(WhereNode root,
        HashSet<TraceSearchWhereField> fields)
    {
        _root = root;
        _fields = fields;
    }

    public bool Matches(in TraceSearchWhereRow row) => _root.Eval(row);

    public static bool TryParse(string text,
        out TraceSearchWhereClause clause, out string error)
    {
        clause = null;
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "expected a condition.";
            return false;
        }
        try
        {
            List<Token> tokens = Tokenize(text);
            var parser = new Parser(tokens);
            WhereNode root = parser.Parse();
            var fields = new HashSet<TraceSearchWhereField>();
            root.CollectFields(fields);
            clause = new TraceSearchWhereClause(root, fields);
            return true;
        }
        catch (FormatException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Rejects fields that cannot exist in the selected query scope. The
    /// official TQL type system is stricter; this keeps errors visible in the
    /// Finder status instead of silently returning zero results.
    /// </summary>
    public bool ValidateScope(TraceSearchScope scope, out string error)
    {
        error = null;
        if (scope == TraceSearchScope.Time)
        {
            error = "where clauses are not supported for time searches.";
            return false;
        }
        if (scope == TraceSearchScope.Help)
        {
            error = "where clauses are not supported for help searches.";
            return false;
        }

        TraceSearchWhereField? instanceField = null;
        TraceSearchWhereField? eventField = null;
        foreach (TraceSearchWhereField field in _fields)
        {
            if (IsInstanceOnly(field) && !instanceField.HasValue)
                instanceField = field;
            if (IsEventOnly(field) && !eventField.HasValue)
                eventField = field;
        }

        if (instanceField.HasValue && eventField.HasValue)
        {
            error = $"mixes event-only field '{FieldName(eventField.Value)}' " +
                    $"with instance-only field '{FieldName(instanceField.Value)}'; " +
                    "use one scope.";
            return false;
        }
        if (scope == TraceSearchScope.Events && instanceField.HasValue)
        {
            error = $"field '{FieldName(instanceField.Value)}' is only valid " +
                    "for instance searches.";
            return false;
        }
        if (scope == TraceSearchScope.Instances && eventField.HasValue)
        {
            error = $"field '{FieldName(eventField.Value)}' is only valid " +
                    "for event searches.";
            return false;
        }
        return true;
    }

    private static bool IsStringField(TraceSearchWhereField field) =>
        field is TraceSearchWhereField.Actor or TraceSearchWhereField.Text
            or TraceSearchWhereField.EventKind;

    private static bool IsTimeField(TraceSearchWhereField field) =>
        field is TraceSearchWhereField.Time or TraceSearchWhereField.Start
            or TraceSearchWhereField.End;

    private static bool IsDurationField(TraceSearchWhereField field) =>
        field is TraceSearchWhereField.Execution
            or TraceSearchWhereField.Response
            or TraceSearchWhereField.Separation
            or TraceSearchWhereField.Period;

    private static bool IsInstanceOnly(TraceSearchWhereField field) =>
        field is TraceSearchWhereField.Execution
            or TraceSearchWhereField.Response
            or TraceSearchWhereField.Fragments
            or TraceSearchWhereField.Separation
            or TraceSearchWhereField.Period
            or TraceSearchWhereField.Index;

    private static bool IsEventOnly(TraceSearchWhereField field) =>
        field is TraceSearchWhereField.Text or TraceSearchWhereField.EventKind;

    private static string FieldName(TraceSearchWhereField field) =>
        field switch
        {
            TraceSearchWhereField.Time => "time",
            TraceSearchWhereField.Start => "start",
            TraceSearchWhereField.End => "end",
            TraceSearchWhereField.Execution => "execution",
            TraceSearchWhereField.Response => "response",
            TraceSearchWhereField.Fragments => "fragments",
            TraceSearchWhereField.Separation => "separation",
            TraceSearchWhereField.Period => "period",
            TraceSearchWhereField.Index => "index",
            TraceSearchWhereField.Priority => "priority",
            TraceSearchWhereField.Cpu => "cpu",
            TraceSearchWhereField.Actor => "actor",
            TraceSearchWhereField.Text => "text",
            TraceSearchWhereField.EventKind => "kind",
            _ => "?",
        };

    private static bool TryResolveField(string name,
        out TraceSearchWhereField field)
    {
        name = (name ?? "").Trim();
        int dot = name.LastIndexOf('.');
        if (dot >= 0 && dot + 1 < name.Length)
            name = name.Substring(dot + 1);
        return Aliases.TryGetValue(name, out field);
    }

    private static bool TryGetNumber(TraceSearchWhereField field,
        in TraceSearchWhereRow row, out double value)
    {
        switch (field)
        {
            case TraceSearchWhereField.Time:
            case TraceSearchWhereField.Start:
                value = row.Time;
                return true;
            case TraceSearchWhereField.End:
                value = row.EndTime;
                return true;
            case TraceSearchWhereField.Execution:
                if (row.Instance != null)
                {
                    value = row.Instance.Execution;
                    return true;
                }
                break;
            case TraceSearchWhereField.Response:
                if (row.Instance != null)
                {
                    value = row.Instance.Response;
                    return true;
                }
                break;
            case TraceSearchWhereField.Fragments:
                if (row.Instance != null)
                {
                    value = row.Instance.Fragmentation;
                    return true;
                }
                break;
            case TraceSearchWhereField.Separation:
                if (TryGetPreviousInstance(in row, out TraceInstance previous))
                {
                    value = row.Instance.Start - previous.End;
                    return true;
                }
                break;
            case TraceSearchWhereField.Period:
                if (TryGetPreviousInstance(in row, out TraceInstance prior))
                {
                    value = row.Instance.Start - prior.Start;
                    return true;
                }
                break;
            case TraceSearchWhereField.Index:
                if (row.Instance != null)
                {
                    value = row.Instance.Index + 1;
                    return true;
                }
                break;
            case TraceSearchWhereField.Priority:
                if (row.Actor != null)
                {
                    value = row.Actor.Priority;
                    return true;
                }
                break;
            case TraceSearchWhereField.Cpu:
                if (row.Cpu.HasValue)
                {
                    value = row.Cpu.Value;
                    return true;
                }
                break;
        }
        value = 0;
        return false;
    }

    private static bool TryGetPreviousInstance(in TraceSearchWhereRow row,
        out TraceInstance previous)
    {
        previous = null;
        TraceInstance current = row.Instance;
        if (current == null) return false;
        TraceActor actor = current.Actor ?? row.Actor;
        if (actor == null) return false;
        List<TraceInstance> instances = TraceInstanceQueries.ForActor(actor);
        int index = instances.IndexOf(current);
        if (index < 0)
        {
            index = instances.FindIndex(i =>
                Math.Abs(i.Start - current.Start) < 1e-12 &&
                Math.Abs(i.End - current.End) < 1e-12);
        }
        if (index <= 0) return false;
        previous = instances[index - 1];
        return true;
    }

    private static string GetString(TraceSearchWhereField field,
        in TraceSearchWhereRow row)
    {
        switch (field)
        {
            case TraceSearchWhereField.Actor:
                return row.ActorName ?? row.Actor?.Name;
            case TraceSearchWhereField.Text:
                return row.Text;
            case TraceSearchWhereField.EventKind:
                return row.EventKind;
            default:
                return null;
        }
    }

    private static bool TryConvertNumeric(TraceSearchWhereField field,
        WhereValue value, out double result, out string error)
    {
        result = 0;
        error = null;
        string raw = (value.Raw ?? "").Replace(",", "");

        if (IsTimeField(field))
        {
            string text = raw + (value.Unit ?? "");
            if (!TraceSearchEngine.TryParseTimeValue(text, out result))
            {
                error = $"invalid time value '{text}'.";
                return false;
            }
            return true;
        }

        if (!double.TryParse(raw, NumberStyles.Float,
                CultureInfo.InvariantCulture, out double number) ||
            double.IsNaN(number) || double.IsInfinity(number))
        {
            error = $"invalid number '{value.Raw}'.";
            return false;
        }

        if (IsDurationField(field))
        {
            double scale = 1;
            if (!string.IsNullOrEmpty(value.Unit) &&
                !TryUnitScale(value.Unit, out scale))
            {
                error = $"unknown unit '{value.Unit}'.";
                return false;
            }
            result = number * scale;
            return true;
        }

        if (!string.IsNullOrEmpty(value.Unit))
        {
            error = $"field '{FieldName(field)}' does not take a unit.";
            return false;
        }
        result = number;
        return true;
    }

    private static bool TryUnitScale(string unit, out double scale)
    {
        switch ((unit ?? "").Trim().ToLowerInvariant())
        {
            case "ns":
                scale = 1e-9;
                return true;
            case "us":
            case "µs":
            case "μs":
                scale = 1e-6;
                return true;
            case "ms":
                scale = 1e-3;
                return true;
            case "s":
            case "sec":
                scale = 1;
                return true;
            case "tick":
            case "ticks":
                scale = TraceFormat.TickSeconds;
                return true;
            default:
                scale = 1;
                return false;
        }
    }

    private static bool IsUnit(string text)
    {
        switch ((text ?? "").ToLowerInvariant())
        {
            case "ns":
            case "us":
            case "µs":
            case "μs":
            case "ms":
            case "s":
            case "sec":
            case "tick":
            case "ticks":
                return true;
            default:
                return false;
        }
    }

    // ---------------------------------------------------------------- AST

    private abstract class WhereNode
    {
        public abstract bool Eval(in TraceSearchWhereRow row);
        public abstract void CollectFields(
            HashSet<TraceSearchWhereField> fields);
    }

    private sealed class AndNode : WhereNode
    {
        private readonly WhereNode _left;
        private readonly WhereNode _right;

        public AndNode(WhereNode left, WhereNode right)
        {
            _left = left;
            _right = right;
        }

        public override bool Eval(in TraceSearchWhereRow row) =>
            _left.Eval(in row) && _right.Eval(in row);

        public override void CollectFields(
            HashSet<TraceSearchWhereField> fields)
        {
            _left.CollectFields(fields);
            _right.CollectFields(fields);
        }
    }

    private sealed class OrNode : WhereNode
    {
        private readonly WhereNode _left;
        private readonly WhereNode _right;

        public OrNode(WhereNode left, WhereNode right)
        {
            _left = left;
            _right = right;
        }

        public override bool Eval(in TraceSearchWhereRow row) =>
            _left.Eval(in row) || _right.Eval(in row);

        public override void CollectFields(
            HashSet<TraceSearchWhereField> fields)
        {
            _left.CollectFields(fields);
            _right.CollectFields(fields);
        }
    }

    private sealed class NumericCompareNode : WhereNode
    {
        private const double Epsilon = 1e-12;
        private readonly TraceSearchWhereField _field;
        private readonly string _op;
        private readonly double _value;

        public NumericCompareNode(TraceSearchWhereField field, string op,
            double value)
        {
            _field = field;
            _op = op;
            _value = value;
        }

        public override bool Eval(in TraceSearchWhereRow row)
        {
            if (!TryGetNumber(_field, in row, out double actual))
                return false;
            return _op switch
            {
                "=" => Math.Abs(actual - _value) <= Epsilon,
                "==" => Math.Abs(actual - _value) <= Epsilon,
                "!=" => Math.Abs(actual - _value) > Epsilon,
                "<" => actual < _value - Epsilon,
                "<=" => actual <= _value + Epsilon,
                ">" => actual > _value + Epsilon,
                ">=" => actual >= _value - Epsilon,
                _ => false,
            };
        }

        public override void CollectFields(
            HashSet<TraceSearchWhereField> fields) => fields.Add(_field);
    }

    private sealed class BetweenNode : WhereNode
    {
        private const double Epsilon = 1e-12;
        private readonly TraceSearchWhereField _field;
        private readonly double _min;
        private readonly double _max;

        public BetweenNode(TraceSearchWhereField field, double first,
            double second)
        {
            _field = field;
            _min = Math.Min(first, second);
            _max = Math.Max(first, second);
        }

        public override bool Eval(in TraceSearchWhereRow row)
        {
            if (!TryGetNumber(_field, in row, out double actual))
                return false;
            return actual >= _min - Epsilon && actual <= _max + Epsilon;
        }

        public override void CollectFields(
            HashSet<TraceSearchWhereField> fields) => fields.Add(_field);
    }

    private sealed class StringCompareNode : WhereNode
    {
        private readonly TraceSearchWhereField _field;
        private readonly string _op;
        private readonly string _value;

        public StringCompareNode(TraceSearchWhereField field, string op,
            string value)
        {
            _field = field;
            _op = op;
            _value = value ?? "";
        }

        public override bool Eval(in TraceSearchWhereRow row)
        {
            string actual = GetString(_field, in row);
            if (actual == null) return false;
            return _op switch
            {
                "=" => string.Equals(actual, _value,
                    StringComparison.OrdinalIgnoreCase),
                "==" => string.Equals(actual, _value,
                    StringComparison.OrdinalIgnoreCase),
                "!=" => !string.Equals(actual, _value,
                    StringComparison.OrdinalIgnoreCase),
                "contains" => actual.IndexOf(_value,
                    StringComparison.OrdinalIgnoreCase) >= 0,
                "startswith" => actual.StartsWith(_value,
                    StringComparison.OrdinalIgnoreCase),
                "endswith" => actual.EndsWith(_value,
                    StringComparison.OrdinalIgnoreCase),
                _ => false,
            };
        }

        public override void CollectFields(
            HashSet<TraceSearchWhereField> fields) => fields.Add(_field);
    }

    // ----------------------------------------------------------- tokenizer

    private enum TokenKind
    {
        Ident,
        Number,
        String,
        Op,
        LParen,
        RParen,
        End,
    }

    private readonly struct Token
    {
        public readonly TokenKind Kind;
        public readonly string Text;
        public readonly int Position;

        public Token(TokenKind kind, string text, int position)
        {
            Kind = kind;
            Text = text;
            Position = position;
        }
    }

    private readonly struct WhereValue
    {
        public readonly string Raw;
        public readonly string Unit;

        public WhereValue(string raw, string unit)
        {
            Raw = raw;
            Unit = unit;
        }
    }

    private static List<Token> Tokenize(string text)
    {
        var tokens = new List<Token>();
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

            int start = i;
            if (c == '(')
            {
                tokens.Add(new Token(TokenKind.LParen, "(", i));
                i++;
                continue;
            }
            if (c == ')')
            {
                tokens.Add(new Token(TokenKind.RParen, ")", i));
                i++;
                continue;
            }
            if (c == '&')
            {
                if (i + 1 < text.Length && text[i + 1] == '&')
                {
                    tokens.Add(new Token(TokenKind.Op, "&&", i));
                    i += 2;
                    continue;
                }
                throw new FormatException(
                    $"Unexpected '&' at position {i}; use 'and'.");
            }
            if (c == '|')
            {
                if (i + 1 < text.Length && text[i + 1] == '|')
                {
                    tokens.Add(new Token(TokenKind.Op, "||", i));
                    i += 2;
                    continue;
                }
                throw new FormatException(
                    $"Unexpected '|' at position {i}; use 'or'.");
            }
            if (c == '\'' || c == '"')
            {
                char quote = c;
                i++;
                var builder = new StringBuilder();
                bool closed = false;
                while (i < text.Length)
                {
                    char ch = text[i++];
                    if (ch == quote)
                    {
                        closed = true;
                        break;
                    }
                    if (ch == '\\' && i < text.Length)
                    {
                        char escaped = text[i++];
                        builder.Append(escaped switch
                        {
                            'n' => '\n',
                            'r' => '\r',
                            't' => '\t',
                            '\\' => '\\',
                            '\'' => '\'',
                            '"' => '"',
                            _ => escaped,
                        });
                    }
                    else
                    {
                        builder.Append(ch);
                    }
                }
                if (!closed)
                {
                    throw new FormatException(
                        $"unterminated string at position {start}.");
                }
                tokens.Add(new Token(TokenKind.String, builder.ToString(),
                    start));
                continue;
            }
            if (c is '>' or '<' or '=' or '!')
            {
                string op;
                if (i + 1 < text.Length && text[i + 1] == '=')
                {
                    op = text.Substring(i, 2);
                    i += 2;
                }
                else
                {
                    op = c.ToString();
                    i++;
                }
                if (op == "!")
                {
                    throw new FormatException(
                        $"Unexpected '!' at position {start}; use '!='.");
                }
                tokens.Add(new Token(TokenKind.Op, op, start));
                continue;
            }
            if (IsNumberStart(text, i))
            {
                int j = i;
                if (text[j] == '-') j++;
                while (j < text.Length &&
                       (char.IsDigit(text[j]) || text[j] == '.' ||
                        text[j] == ':' || text[j] == ','))
                {
                    j++;
                }
                if (j == i || (j == i + 1 && text[i] == '-'))
                {
                    throw new FormatException(
                        $"invalid number at position {i}.");
                }
                tokens.Add(new Token(TokenKind.Number,
                    text.Substring(i, j - i), i));
                i = j;
                continue;
            }
            if (char.IsLetter(c) || c == '_')
            {
                int j = i + 1;
                while (j < text.Length &&
                       (char.IsLetterOrDigit(text[j]) || text[j] == '_' ||
                        text[j] == '.'))
                {
                    j++;
                }
                tokens.Add(new Token(TokenKind.Ident,
                    text.Substring(i, j - i), i));
                i = j;
                continue;
            }

            throw new FormatException(
                $"unexpected character '{c}' at position {i}.");
        }

        tokens.Add(new Token(TokenKind.End, "", text.Length));
        return tokens;
    }

    private static bool IsNumberStart(string text, int index)
    {
        char c = text[index];
        if (char.IsDigit(c)) return true;
        if (c == '.' && index + 1 < text.Length &&
            char.IsDigit(text[index + 1]))
        {
            return true;
        }
        if (c == '-' && index + 1 < text.Length &&
            (char.IsDigit(text[index + 1]) || text[index + 1] == '.'))
        {
            return true;
        }
        return false;
    }

    // -------------------------------------------------------------- parser

    private sealed class Parser
    {
        // User-entered nested parentheses must not overflow the stack.
        private const int MaxDepth = 64;
        private readonly List<Token> _tokens;
        private int _position;
        private int _depth;

        public Parser(List<Token> tokens)
        {
            _tokens = tokens;
        }

        public WhereNode Parse()
        {
            WhereNode node = ParseOr();
            Token token = Peek();
            if (token.Kind != TokenKind.End)
            {
                throw new FormatException(
                    $"unexpected '{token.Text}' at position {token.Position}.");
            }
            return node;
        }

        private WhereNode ParseOr()
        {
            WhereNode left = ParseAnd();
            while (MatchIdent("or") || MatchOp("||"))
            {
                WhereNode right = ParseAnd();
                left = new OrNode(left, right);
            }
            return left;
        }

        private WhereNode ParseAnd()
        {
            WhereNode left = ParsePrimary();
            while (MatchIdent("and") || MatchOp("&&"))
            {
                WhereNode right = ParsePrimary();
                left = new AndNode(left, right);
            }
            return left;
        }

        private WhereNode ParsePrimary()
        {
            if (Peek().Kind == TokenKind.LParen)
            {
                if (++_depth > MaxDepth)
                {
                    throw new FormatException(
                        "where clause is nested too deeply.");
                }
                _position++;
                try
                {
                    WhereNode node = ParseOr();
                    if (Peek().Kind != TokenKind.RParen)
                    {
                        throw new FormatException(
                            $"expected ')' at position {Peek().Position}.");
                    }
                    _position++;
                    return node;
                }
                finally
                {
                    _depth--;
                }
            }
            return ParseComparison();
        }

        private WhereNode ParseComparison()
        {
            Token fieldToken = Expect(TokenKind.Ident, "a field name");
            if (!TryResolveField(fieldToken.Text, out var field))
            {
                throw new FormatException(
                    $"unknown field '{fieldToken.Text}'. Supported fields: " +
                    "time, start, end, execution, response, fragments, " +
                    "separation, period, index, priority, cpu, actor, " +
                    "text, kind.");
            }

            string op;
            if (MatchIdent("contains"))
            {
                op = "contains";
            }
            else if (MatchIdent("starts"))
            {
                ExpectIdent("with");
                op = "startswith";
            }
            else if (MatchIdent("ends"))
            {
                ExpectIdent("with");
                op = "endswith";
            }
            else if (MatchIdent("between"))
            {
                op = "between";
            }
            else if (MatchOp(">="))
            {
                op = ">=";
            }
            else if (MatchOp("<="))
            {
                op = "<=";
            }
            else if (MatchOp("!="))
            {
                op = "!=";
            }
            else if (MatchOp("=="))
            {
                op = "==";
            }
            else if (MatchOp("="))
            {
                op = "=";
            }
            else if (MatchOp(">"))
            {
                op = ">";
            }
            else if (MatchOp("<"))
            {
                op = "<";
            }
            else
            {
                throw new FormatException(
                    $"expected a comparison operator after " +
                    $"'{fieldToken.Text}' at position {Peek().Position}.");
            }

            if (IsStringField(field))
            {
                if (op == "between" || op == ">" || op == "<" ||
                    op == ">=" || op == "<=")
                {
                    throw new FormatException(
                        $"operator '{op}' is not valid for text field " +
                        $"'{FieldName(field)}'.");
                }
                return new StringCompareNode(field, op, ParseStringValue());
            }

            if (op == "contains" || op == "startswith" || op == "endswith")
            {
                throw new FormatException(
                    $"operator '{op}' is not valid for numeric field " +
                    $"'{FieldName(field)}'.");
            }

            if (op == "between")
            {
                double first = ToDouble(field, ParseNumericValue());
                ExpectIdent("and");
                double second = ToDouble(field, ParseNumericValue());
                return new BetweenNode(field, first, second);
            }

            return new NumericCompareNode(field, op,
                ToDouble(field, ParseNumericValue()));
        }

        private double ToDouble(TraceSearchWhereField field, WhereValue value)
        {
            if (!TryConvertNumeric(field, value, out double result,
                    out string error))
            {
                throw new FormatException(error);
            }
            return result;
        }

        private WhereValue ParseNumericValue()
        {
            Token token = Peek();
            if (token.Kind != TokenKind.Number &&
                token.Kind != TokenKind.String)
            {
                throw new FormatException(
                    $"expected a number at position {token.Position}.");
            }
            _position++;
            string unit = null;
            if (Peek().Kind == TokenKind.Ident && IsUnit(Peek().Text))
            {
                unit = Next().Text;
            }
            return new WhereValue(token.Text, unit);
        }

        private string ParseStringValue()
        {
            Token token = Peek();
            if (token.Kind is TokenKind.String or TokenKind.Ident
                or TokenKind.Number)
            {
                _position++;
                return token.Text;
            }
            throw new FormatException(
                $"expected a text value at position {token.Position}.");
        }

        private Token Peek() => _position < _tokens.Count
            ? _tokens[_position]
            : new Token(TokenKind.End, "", 0);

        private Token Next()
        {
            Token token = Peek();
            if (_position < _tokens.Count) _position++;
            return token;
        }

        private Token Expect(TokenKind kind, string description)
        {
            Token token = Peek();
            if (token.Kind != kind)
            {
                throw new FormatException(
                    $"expected {description} at position {token.Position}.");
            }
            _position++;
            return token;
        }

        private void ExpectIdent(string text)
        {
            if (MatchIdent(text)) return;
            throw new FormatException(
                $"expected '{text}' at position {Peek().Position}.");
        }

        private bool MatchIdent(string text)
        {
            Token token = Peek();
            if (token.Kind == TokenKind.Ident &&
                string.Equals(token.Text, text,
                    StringComparison.OrdinalIgnoreCase))
            {
                _position++;
                return true;
            }
            return false;
        }

        private bool MatchOp(string op)
        {
            Token token = Peek();
            if (token.Kind == TokenKind.Op && token.Text == op)
            {
                _position++;
                return true;
            }
            return false;
        }
    }
}

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AgentTodo.Priority;

/// <summary>The native result; the binding does not reinterpret its members.</summary>
public sealed record ScoreResult(
    [property: JsonPropertyName("score")] int Score,
    [property: JsonPropertyName("class")] string Class);

/// <summary>The sole specified error category. No result is returned on this exception.</summary>
public sealed class InvalidInputException : Exception
{
    public InvalidInputException() : base("invalid-input") { }
}

/// <summary>
/// Raw-byte invocation boundary used by the adapter. Object is deliberate: a replacement
/// subject can return another native value without the adapter coercing it to ScoreResult.
/// The expected native result type is ScoreResult.
/// </summary>
public interface IScoreSubject
{
    object? Score(ReadOnlyMemory<byte> text);
}

public sealed class PrioritySubject : IScoreSubject
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    object IScoreSubject.Score(ReadOnlyMemory<byte> text) => Score(text);

    public ScoreResult Score(ReadOnlyMemory<byte> text)
    {
        // A JSON reader need not decode every token. Independently require valid UTF-8
        // throughout the input, without replacing bytes or transcoding to a string.
        try
        {
            StrictUtf8.GetCharCount(text.Span);
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidInputException();
        }

        int importance, urgency, overdueDays;
        bool blocked;
        try
        {
            (importance, urgency, overdueDays, blocked) = ReadInput(text.Span);
        }
        catch (JsonException)
        {
            throw new InvalidInputException();
        }

        int score = Math.Clamp(4 * importance + 4 * urgency
            + Math.Min(20, 2 * overdueDays) - (blocked ? 15 : 0), 0, 100);
        string classification = score switch
        {
            < 25 => "low",
            < 50 => "normal",
            < 75 => "high",
            _ => "urgent"
        };
        return new ScoreResult(score, classification);
    }

    private static (int, int, int, bool) ReadInput(ReadOnlySpan<byte> text)
    {
        var reader = new Utf8JsonReader(text, new JsonReaderOptions
        {
            AllowTrailingCommas = false,
            CommentHandling = JsonCommentHandling.Disallow
        });

        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            throw new InvalidInputException();

        int seen = 0;
        int importance = 0, urgency = 0, overdueDays = 0;
        bool blocked = false;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                if (seen != 15 || reader.Read())
                    throw new InvalidInputException();
                return (importance, urgency, overdueDays, blocked);
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
                throw new InvalidInputException();

            // Exact, unescaped name spellings are required by this implementation.
            // The draft excludes escaped member names, so this choice is not a claim.
            ReadOnlySpan<byte> name = reader.ValueSpan;
            int member = name.SequenceEqual("importance"u8) ? 1
                : name.SequenceEqual("urgency"u8) ? 2
                : name.SequenceEqual("overdueDays"u8) ? 4
                : name.SequenceEqual("blocked"u8) ? 8
                : 0;
            if (member == 0 || (seen & member) != 0 || !reader.Read())
                throw new InvalidInputException();
            seen |= member;

            switch (member)
            {
                case 1: importance = ReadInteger(ref reader, 10); break;
                case 2: urgency = ReadInteger(ref reader, 10); break;
                case 4: overdueDays = ReadInteger(ref reader, 36500); break;
                case 8:
                    blocked = reader.TokenType switch
                    {
                        JsonTokenType.True => true,
                        JsonTokenType.False => false,
                        _ => throw new InvalidInputException()
                    };
                    break;
            }
        }
        throw new InvalidInputException();
    }

    private static int ReadInteger(ref Utf8JsonReader reader, int maximum)
    {
        if (reader.TokenType != JsonTokenType.Number)
            throw new InvalidInputException();
        ReadOnlySpan<byte> literal = reader.ValueSpan;
        if (literal.IsEmpty || (literal.Length > 1 && literal[0] == (byte)'0'))
            throw new InvalidInputException();

        int value = 0;
        foreach (byte digit in literal)
        {
            if (digit < (byte)'0' || digit > (byte)'9')
                throw new InvalidInputException();
            int next = digit - (byte)'0';
            // Range-check before multiplying: arbitrary-length literals cannot overflow.
            if (value > maximum / 10 || (value == maximum / 10 && next > maximum % 10))
                throw new InvalidInputException();
            value = value * 10 + next;
        }
        return value;
    }
}

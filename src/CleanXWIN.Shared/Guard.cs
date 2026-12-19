namespace CleanXWIN.Shared;

/// <summary>Argument validation helpers used across the solution.</summary>
public static class Guard
{
    /// <summary>Throws when the string is null, empty or whitespace.</summary>
    public static string NotEmpty(string? value, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Value must not be empty.", parameterName);
        }

        return value;
    }

    /// <summary>Throws when the object is null.</summary>
    public static T NotNull<T>(T? value, string parameterName)
        where T : class
    {
        return value ?? throw new ArgumentNullException(parameterName);
    }

    /// <summary>Throws when the value is negative.</summary>
    public static long NotNegative(long value, string parameterName)
    {
        if (value < 0)
        {
            throw new ArgumentOutOfRangeException(parameterName, value, "Value must not be negative.");
        }

        return value;
    }

    /// <summary>Ensures a value falls inside an inclusive range.</summary>
    public static int InRange(int value, int minimum, int maximum, string parameterName)
    {
        if (value < minimum || value > maximum)
        {
            throw new ArgumentOutOfRangeException(parameterName, value, $"Value must be between {minimum} and {maximum}.");
        }

        return value;
    }
}

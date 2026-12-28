using System.Text;

public static class PlayerIdentityUtility
{
    public const int MaxDisplayNameLength = 12;

    public static string SanitizeDisplayName(string rawName, string fallback)
    {
        string source = string.IsNullOrWhiteSpace(rawName) ? fallback : rawName.Trim();
        StringBuilder sanitized = new StringBuilder(MaxDisplayNameLength);
        bool previousWasSpace = false;

        foreach (char character in source)
        {
            bool isAsciiLetter = character >= 'A' && character <= 'Z' || character >= 'a' && character <= 'z';
            bool isDigit = character >= '0' && character <= '9';
            bool isSpace = character == ' ';
            if (!isAsciiLetter && !isDigit && !isSpace && character != '_' && character != '-')
                continue;

            if (isSpace && (previousWasSpace || sanitized.Length == 0))
                continue;

            sanitized.Append(character);
            previousWasSpace = isSpace;
            if (sanitized.Length >= MaxDisplayNameLength)
                break;
        }

        string result = sanitized.ToString().Trim();
        return string.IsNullOrEmpty(result) ? "Player" : result;
    }

    public static string GetFallbackName(int connectionId)
    {
        return $"Player {connectionId + 1}";
    }
}

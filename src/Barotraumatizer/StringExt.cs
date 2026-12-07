namespace Barotraumatizer;

public static class StringExt
{
    extension(string str)
    {
        public string FromEnvRequired(string? @default = null) => Environment.GetEnvironmentVariable(str) ?? @default ?? throw new InvalidOperationException($"{str} environment variable is not set.");
    }
}
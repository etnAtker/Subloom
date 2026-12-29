namespace Subloom.Transport;

public sealed record Limits(int Capacity = 4, int Timeout = 30, int MaxBytes = 16 * 1024 * 1024, int Redirects = 5)
{
    public static Limits Read()
    {
        int Value(string name, int fallback, int minimum = 1) => int.TryParse(Environment.GetEnvironmentVariable(name), out var n)
            && n >= minimum ? n : fallback;
        return new(Value("FETCH_CAPACITY", 4), Value("FETCH_TIMEOUT", 30), Value("FETCH_MAX_BYTES", 16777216),
            Value("FETCH_REDIRECTS", 5, 0));
    }
}

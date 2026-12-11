using System.Globalization;

namespace DotFuzz.Tests;

// FuzzySharp sorts tokens and lowercases text using the current culture.
// Scope the reference culture to this test's execution context.
internal sealed class OracleCulture : IDisposable
{
    private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

    public OracleCulture(string name = "en-US") =>
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);

    public void Dispose() => CultureInfo.CurrentCulture = _previous;
}

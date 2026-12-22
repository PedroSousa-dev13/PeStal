using System.Globalization;

namespace SymDsp.Tests;

public class CppCultureTests
{
    /// <summary>
    /// Generated C++ must not depend on the machine's culture. With a comma decimal separator,
    /// "(x * 0.5)" became "(x * 0,5)", which C++ silently compiles as the comma operator. sv-SE covers both
    /// the comma and U+2212 as the minus sign.
    /// </summary>
    [Fact]
    public void CppOutputDoesNotDependOnCulture()
    {
        var effectCase = EffectCases.Get("MultibandNoiseGate");
        var previous = CultureInfo.CurrentCulture;

        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            string expected = effectCase.CompileCpp("Effect");

            CultureInfo.CurrentCulture = new CultureInfo("sv-SE");
            string actual = effectCase.CompileCpp("Effect");

            Assert.Equal(expected, actual);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}

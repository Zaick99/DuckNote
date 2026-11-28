using DuckNote.Notes.Security;

namespace DuckNote.Notes.Tests;

/// <summary>Il giudizio sulla password: le scelte prevedibili restano deboli, le frasi di parole a caso no.</summary>
public class PasswordStrengthTests
{
    [Theory]
    [InlineData("Estate2026!")]
    [InlineData("password123")]
    [InlineData("P4ssw0rd!")]
    [InlineData("qwertyuiop")]
    [InlineData("aaaaaaaaaaaa")]
    [InlineData("abcdefgh1234")]
    [InlineData("juventus1897")]
    [InlineData("Ducknote2026")]
    public void Predictable_choices_stay_weak(string password)
    {
        PasswordAdvice advice = PasswordStrength.Judge(password);
        Assert.True(advice.Bits < 40, $"{password}: {advice.Bits} bit");
        Assert.Equal("debole", advice.Word);
    }

    [Fact]
    public void The_hint_names_what_makes_it_guessable()
    {
        Assert.Contains("estate", PasswordStrength.Judge("Estate2026!").Hint);
        Assert.Contains("1234", PasswordStrength.Judge("zebrone1234").Hint, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ripetuti", PasswordStrength.Judge("xxxxxxxxzz").Hint);
        Assert.Contains("Troppo corta", PasswordStrength.Judge("Ab3$").Hint);
    }

    [Theory]
    [InlineData("cavallo batteria graffetta corretta", 50)]
    [InlineData("lampione fragola tegola orbita cometa", 60)]
    [InlineData("Xk9#mQ2$vL7&wP4!", 64)]
    public void Long_random_choices_are_strong(string password, int atLeast)
    {
        PasswordAdvice advice = PasswordStrength.Judge(password);
        Assert.True(advice.Bits >= atLeast, $"{password}: {advice.Bits} bit");
        Assert.Contains("gestore di password", advice.Hint);
    }

    [Fact]
    public void Nothing_is_called_a_textbook_password_any_more()
    {
        foreach (int bits in new[] { 10, 45, 55, 80, 200 })
        {
            Assert.NotEqual("da manuale", PasswordStrength.Describe(bits).Word);
        }
    }

    [Fact]
    public void An_empty_box_gets_the_passphrase_advice()
    {
        PasswordAdvice advice = PasswordStrength.Judge(string.Empty);
        Assert.Equal(0, advice.Bits);
        Assert.Equal(PasswordStrength.FirstHint, advice.Hint);
    }
}

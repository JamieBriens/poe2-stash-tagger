namespace StashTagger.Tests;

/// <summary>Needs real screenshots of the game. They show chat and other players, so they aren't in the repository and the test is skipped.</summary>
public sealed class PictureFactAttribute : FactAttribute
{
    public PictureFactAttribute() => Skip = Pictures.Missing;
}

public sealed class PictureTheoryAttribute : TheoryAttribute
{
    public PictureTheoryAttribute() => Skip = Pictures.Missing;
}

internal static class Pictures
{
    public static string? Missing => File.Exists(TestData.PathOf("1.png")) ? null : "needs a screenshot that isn't in the repository";
}

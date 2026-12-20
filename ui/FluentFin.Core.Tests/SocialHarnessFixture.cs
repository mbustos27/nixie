using FluentFin.Core.Social;

namespace FluentFin.Core.Tests;

/// <summary>
/// Opt-in (NIXIE_WRITE_SOCIAL_FIXTURE=&lt;file&gt;): writes a friend code and a signed suggestion pack (two films of the harness's fake library, by their
/// TMDb ids) for tools\ui-harness\offscreen\then-113-clear.ps1, which pastes them into the Friends page. Does nothing otherwise.
/// </summary>
public sealed class SocialHarnessFixture
{
	[Fact]
	public void WriteFixtureWhenAsked()
	{
		if (Environment.GetEnvironmentVariable("NIXIE_WRITE_SOCIAL_FIXTURE") is not { Length: > 0 } path)
		{
			return;
		}

		using var friend = SocialIdentity.Create("Robin");
		var pack = SuggestionPack.Create([new PackTitle(PackTitle.Movie, "Electric Ravenmoor", Tmdb: "15429541"), new PackTitle(PackTitle.Movie, "Island of Ashford", Tmdb: "3551737")], "Watch these two.", new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
		File.WriteAllLines(path, [friend.Me.ToCode(), pack.Encode(friend)]);
	}
}

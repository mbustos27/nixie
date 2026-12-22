using FluentFin.Services;

namespace FluentFin.Tests;

/// <summary>Nixie 1.21 (friend inbox): a link goes to the Nixie of the same data folder, named without its path.</summary>
public class FriendLinksTests
{
	[Fact]
	public void One_key_per_data_folder_however_it_is_written_and_never_its_path()
	{
		var key = FriendLinks.KeyOf(@"C:\Users\someone\AppData\Local\Nixie");
		Assert.Equal(key, FriendLinks.KeyOf(@"c:\users\someone\AppData\Local\Nixie\"));
		Assert.NotEqual(key, FriendLinks.KeyOf(@"C:\Users\someone\AppData\Local\Nixie-dev"));
		Assert.DoesNotContain("someone", key, StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>1.21.1: a page's link put its question over the film.</summary>
	[Fact]
	public async Task A_link_waits_for_the_player_to_close_and_the_last_one_is_asked_about()
	{
		var chrome = new PlayerChrome();
		List<string> said = [], asked = [];
		var links = new LinkAfterPlayer(chrome, said.Add);
		Task Ask(string link) => links.Ask(() =>
		{
			asked.Add(link);
			return Task.CompletedTask;
		});

		await Ask("before");
		Assert.Equal(["before"], asked);

		var film = chrome.Enter();
		await Ask("one");
		await Ask("two");
		Assert.Equal(["before"], asked);
		Assert.Equal([LinkAfterPlayer.Waiting], said);

		film.Dispose();
		Assert.Equal(["before", "two"], asked);

		chrome.Enter().Dispose(); // the next film asks nothing again
		Assert.Equal(2, asked.Count);
	}
}

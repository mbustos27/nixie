using FluentFin.Services;

namespace FluentFin.Tests;

/// <summary>
/// devlogs (2026-12-06, the owner: "Its also kinda been freezing randomly lately"): what the <c>[freeze]</c> line reads from other
/// threads (the UI thread's named work, the page, the last input), and that the app starts the watch in every run. The watch's
/// own timing is FluentFin.Core.Tests' FreezeWatchTests; the line in a real window is then-freeze.ps1's (the gate's freeze check).
/// Alone: these read and clear UiTrail's statics.
/// </summary>
[Collection(FluentFin.Tests.Mpv.AloneCollection.Name)]
public sealed class FreezeWatchHostTests
{
	[Fact]
	public void TheUiThreadsWork_IsNamedWhileItRuns_ThenAsTheLastItRan()
	{
		string? inside = null, nested = null, back = null;
		UiDispatch.Run("the outer work", () =>
		{
			inside = UiDispatch.Work();
			UiDispatch.Run("the inner work", () => nested = UiDispatch.Work());
			back = UiDispatch.Work();
		});

		Assert.Equal("running the outer work", inside);
		Assert.Equal("running the inner work", nested);
		Assert.Equal("running the outer work", back); // the outer one again once the inner is done
		Assert.Matches(@"^last ran the outer work \d+\.\d s ago$", UiDispatch.Work());
	}

	[Fact]
	public void TheLastInput_IsTheNewestKeyPressWheelOrTyping_NeverTheFocusOrAPage()
	{
		UiTrail.Clear();
		Assert.Equal("none yet", UiTrail.LastInput());
		UiTrail.Note("pressed Enter");
		UiTrail.Note("focus on Button PlayButton");
		UiTrail.NotePage(typeof(FreezeWatchHostTests));
		Assert.Matches(@"^pressed Enter \d+\.\d s ago$", UiTrail.LastInput());
		Assert.Equal(nameof(FreezeWatchHostTests), UiTrail.Page);
		UiTrail.Note("wheel");
		UiTrail.Note("wheel");
		Assert.Matches(@"^wheel x2 \d+\.\d s ago$", UiTrail.LastInput());
		UiTrail.Note(UiTrail.Typing);
		UiTrail.Note(UiTrail.Typing);
		Assert.Matches(@"^typing \d+\.\d s ago$", UiTrail.LastInput()); // never a count: a count would say a length
		UiTrail.Clear();
	}

	[Fact]
	public void TheApp_StartsTheWatch_AfterTheTrail_InEveryRun()
	{
		var app = File.ReadAllText(Path.Combine(UiSource(), "App.xaml.cs"));
		var trail = app.IndexOf("Services.UiTrail.Attach(MainWindow.Content);", StringComparison.Ordinal);
		var start = app.IndexOf("Services.FreezeWatchHost.Start(MainWindow, ", StringComparison.Ordinal);
		Assert.True(trail > 0 && start > trail, "the watch starts after the trail it reads");
		// not behind a build or a level: an installed run too
		var line = app[app.LastIndexOf('\n', start)..app.IndexOf('\n', start)];
		Assert.DoesNotContain("if", line, StringComparison.Ordinal);

		var host = File.ReadAllText(Path.Combine(UiSource(), "Services", "FreezeWatchHost.cs"));
		Assert.Contains("new FreezeWatch.Facts(UiTrail.Page, UiTrail.LastInput(), backend.LastState?.State ?? \"none\", UiDispatch.Work())", host, StringComparison.Ordinal);
		Assert.Contains("while (!App.IsClosing)", host, StringComparison.Ordinal);
	}

	[Fact]
	public void TheHarnessBlock_IsADevHook_NamedAsItsWork()
	{
		Assert.Equal(11, (int)HarnessPointer.Kind.Block);
		Assert.False(HarnessPointer.Listens("1", releasePackage: true));
		var hook = File.ReadAllText(Path.Combine(UiSource(), "Services", "HarnessPointer.cs"));
		Assert.Contains("UiDispatch.Run(BlockWork, () => Thread.Sleep(Math.Clamp(high, 0, 30_000)));", hook, StringComparison.Ordinal);
		// then-freeze.ps1 posts the hook's message by the number its start line names (it compiles no type of its own)
		Assert.Contains("the pointer hook listens ({Variable}=1, a dev build; message {MessageId})", hook, StringComparison.Ordinal);
	}

	private static string UiSource([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
		Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "FluentFin"));
}

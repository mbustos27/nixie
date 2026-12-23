using FluentFin.Services;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.23.2: <see cref="WhileLoaded.Hold"/> ignores an Unloaded that finds its element loaded. A page kept whole that comes
/// back within a moment (Back pressed as a page opens) gets the Loaded of its return first and the Unloaded of its leaving
/// after it; that late Unloaded detached the page (or a row of it) while it was on screen, and it heard nothing of its view
/// model until it was loaded again. An element that really left is detached as before, and never attached twice.
/// </summary>
public sealed class WhileLoadedTests
{
	private sealed class Element
	{
		public bool IsLoaded;
		public int Attached;
		public int Shown;
		public readonly Action Loaded;
		public readonly Action Unloaded;

		public Element()
		{
			(Loaded, Unloaded) = WhileLoaded.Handlers(() => IsLoaded, () => Attached++, () => Attached = Math.Max(0, Attached - 1), () => Shown++);
			Attached++; // Hold attaches at once (what the view model says while the page arrives counts)
		}

		public void Arrives()
		{
			IsLoaded = true;
			Loaded();
		}

		public void Leaves()
		{
			IsLoaded = false;
			Unloaded();
		}
	}

	[Fact]
	public void AnUnloadedThatComesAfterTheLoadedOfAReturn_LeavesTheElementAttached()
	{
		var page = new Element();
		page.Arrives();
		Assert.Equal((1, 1), (page.Attached, page.Shown));

		// left and back within a moment: WinUI raises the return's Loaded, then the leaving's Unloaded, with the page loaded
		page.IsLoaded = true;
		page.Loaded();
		page.Unloaded();
		Assert.Equal(1, page.Attached); // on screen: it still hears its view model
		Assert.Equal(2, page.Shown);

		// it really leaves: detached
		page.Leaves();
		Assert.Equal(0, page.Attached);

		// and a second, late Unloaded of that leaving changes nothing
		page.Unloaded();
		Assert.Equal(0, page.Attached);

		// back again: attached once
		page.Arrives();
		Assert.Equal(1, page.Attached);
	}

	[Fact]
	public void TheUsualOrder_AttachesOnceAndDetachesOnLeaving()
	{
		var page = new Element();
		for (var i = 0; i < 3; i++)
		{
			page.Arrives();
			Assert.Equal(1, page.Attached);
			page.Leaves();
			Assert.Equal(0, page.Attached);
		}

		// two Loaded in a row (a theme switch re-parents a page): never twice
		page.Arrives();
		page.Arrives();
		Assert.Equal(1, page.Attached);
	}

	[Fact]
	public void ALoadedThatComesAfterTheElementHasLeft_AttachesNothing()
	{
		var page = new Element();
		page.Arrives();
		page.Leaves();
		Assert.Equal(0, page.Attached);

		// the late Loaded of an arrival, raised when the element is gone again: nothing is attached to what left
		page.Loaded();
		Assert.Equal((0, 1), (page.Attached, page.Shown));
	}

	[Fact]
	public void Hold_ReadsTheElementsOwnIsLoaded()
	{
		var code = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Services", "WhileLoaded.cs")).Replace("\r\n", "\n");
		Assert.Contains("var (loaded, unloaded) = Handlers(() => page.IsLoaded, attach, detach, onLoaded);", code);
		Assert.Contains("page.Loaded += (_, _) => loaded();\n\t\tpage.Unloaded += (_, _) => unloaded();\n\t\tattach();", code);
	}
}

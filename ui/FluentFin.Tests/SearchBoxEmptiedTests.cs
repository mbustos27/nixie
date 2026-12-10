using System.Reactive.Linq;
using System.Reactive.Subjects;
using FluentFin.Core.ViewModels;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.13 (the review of the qol stream, Minor 3): "sunn" typed, deleted before its answer came, Down in the empty box (the recent
/// searches): the answer came and put the "sunn" results over the recent searches, the box still empty. Words gone from the box are
/// dropped (SuggestionGate.Gone): their answer never fills the list, and typing them again searches again.
/// </summary>
public sealed class SearchBoxEmptiedTests
{
	private static string Code(params string[] parts) =>
		File.ReadAllText(AppVersionTests.FindUp(Path.Combine(["ui", "FluentFin", .. parts]))).Replace("\r\n", "\n", StringComparison.Ordinal);

	private static BaseItemDtoQueryResult Found(string name) => new() { Items = [new BaseItemDto { Id = Guid.NewGuid(), Name = name, Type = BaseItemDto_Type.Series }] };

	[Fact]
	public async Task WordsDeletedBeforeTheirAnswer_NeverFillTheList_TheRecentSearchesStay()
	{
		// the box as GlobalSearchBoxBehavior runs it: each change typed through the gate, each update through Shows and the recent guard
		var gate = new Behaviors.SuggestionGate();
		var typed = new Subject<string>();
		var drop = new Subject<System.Reactive.Unit>();
		var late = new TaskCompletionSource<BaseItemDtoQueryResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
		var firstAsked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var searched = new List<string>();
		var sync = new object();
		var list = "nothing";
		var showingRecent = false;

		using var _ = SearchSuggestions.Pipeline(typed, Observable.Never<string>(), query =>
		{
			lock (sync)
			{
				searched.Add(query);
				if (searched.Count == 1)
				{
					firstAsked.TrySetResult();
					return late.Task; // "sunn": its answer comes late
				}
			}

			return Task.FromResult<BaseItemDtoQueryResult?>(Found(query));
		}, TimeSpan.FromMilliseconds(50), drop).Subscribe(update =>
		{
			lock (sync)
			{
				if (!gate.Shows(update.IsDropped, update.Query) || (update.IsDropped && showingRecent))
				{
					return;
				}

				showingRecent = false;
				list = update.IsDropped ? "nothing" : "answer to " + update.Query;
			}
		});

		void Type(string text)
		{
			if (gate.Gone(text))
			{
				drop.OnNext(System.Reactive.Unit.Default);
				return;
			}

			gate.Asked(text);
			typed.OnNext(text);
		}

		async Task<bool> Until(Func<bool> done)
		{
			for (var i = 0; i < 100; i++)
			{
				lock (sync)
				{
					if (done())
					{
						return true;
					}
				}

				await Task.Delay(20);
			}

			return false;
		}

		Type("sunn");
		await firstAsked.Task.WaitAsync(TimeSpan.FromSeconds(5)); // asked, its answer not in
		Type(""); // deleted
		await Task.Delay(150); // the drop's update is in (the list shut)
		lock (sync)
		{
			showingRecent = true; // Down in the empty box: the recent searches
			list = "recent searches";
		}

		late.SetResult(Found("It's Always Sunny"));
		await Task.Delay(300);
		lock (sync)
		{
			Assert.Equal("recent searches", list);
		}

		Type("sunn"); // typed again: searched again (the pipeline forgot it), and its answer fills the list
		Assert.True(await Until(() => list == "answer to sunn"), $"the list: {list}; searched: {string.Join(", ", searched)}");
		Assert.Equal(["sunn", "sunn"], searched);

		// a search's words are never gone; fewer, none or no text are
		Assert.False(gate.Gone("sun"));
		Assert.True(gate.Shows(dropped: false, "sunn"));
		Assert.True(gate.Gone("su"));
		Assert.False(gate.Shows(dropped: false, "sunn"));
		Assert.True(gate.Gone(null));
	}

	[Fact]
	public void TheBox_DropsWordsGoneFromIt_BeforeAskingAny_AndADropLeavesTheRecentSearchesOpen()
	{
		var code = Code("Behaviors", "GlobalSearchBoxBehavior.cs");
		var gone = code.IndexOf("if (_gate.Gone(sender.Text))\n\t\t{\n\t\t\t_drop.OnNext(System.Reactive.Unit.Default);\n\t\t\treturn;\n\t\t}", StringComparison.Ordinal);
		Assert.True(gone > code.IndexOf("private void AssociatedObject_TextChanged(", StringComparison.Ordinal), "TextChanged drops words gone from the box");
		Assert.True(gone < code.IndexOf("_gate.Asked(sender.Text); // 1.8.1", StringComparison.Ordinal), "before any is asked");
		Assert.Contains("if (update.IsDropped && _showingRecent)\n\t\t\t\t\t{\n\t\t\t\t\t\treturn;\n\t\t\t\t\t}", code);
		var recent = code[code.IndexOf("private bool ShowRecent()", StringComparison.Ordinal)..];
		Assert.Contains("_showingRecent = true;", recent[..recent.IndexOf("return true;", StringComparison.Ordinal)]);
		// whatever else fills or empties the list says it no longer holds them
		Assert.Contains("_showingRecent = false;\n\t\t\t\t\tAssociatedObject.ItemsSource = update.Suggestions;", code);
		Assert.Contains("_showingRecent = false; // 1.13 (the review, Minor 3)", code[code.IndexOf("private void Drop()", StringComparison.Ordinal)..]);
	}
}

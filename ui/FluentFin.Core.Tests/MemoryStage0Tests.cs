using System.Text.Json;
using FluentFin.Core;
using FluentFin.Core.SmartCollections;

namespace FluentFin.Core.Tests;

/// <summary>Nixie 1.16 (optimization, stage 0): the index shares what titles hold alike, and MemoryTrim gives committed memory back.</summary>
[Collection(TimedAloneCollection.Name)] // process-wide pool and memory, alone
public class MemoryStage0Tests
{
	private static string Title(string name, string genre) =>
		$$"""{"Id":"{{Guid.NewGuid()}}","Name":"{{name}}","Kind":0,"LibraryId":"{{Guid.Empty}}","OfficialRating":"PG-13","Genres":["{{genre}}","Drama"],"Studios":["Lantern House"],"Countries":["Japan"],"People":[{"Name":"Grace Xu","Kind":"Actor"}]}""";

	[Fact]
	public void Titles_loaded_from_a_saved_index_share_their_common_strings_lists_and_people()
	{
		IndexPool.Clear(); // the suite's big libraries of unique names can have filled it, and a full pool shares nothing new
		var a = JsonSerializer.Deserialize<IndexEntry>(Title("One", "Comedy"))!;
		var b = JsonSerializer.Deserialize<IndexEntry>(Title("Two", "Comedy"))!;

		Assert.Same(a.OfficialRating, b.OfficialRating);
		Assert.Same(a.Genres, b.Genres);       // the same list, not an equal one
		Assert.Same(a.Studios, b.Studios);
		Assert.Same(a.Countries, b.Countries);
		Assert.Same(a.People[0], b.People[0]);
		Assert.Equal(["Comedy", "Drama"], b.Genres);
		Assert.NotSame(a.Name, b.Name);        // names stay each title's own
	}

	[Fact]
	public void The_pool_is_bounded_and_never_refuses_a_value()
	{
		var long1 = new string('x', 500);
		var long2 = new string('x', 500);
		Assert.Same(long2, IndexPool.Of(long2)); // a long string is returned as it came, never pooled
		Assert.NotSame(long1, IndexPool.Of(long2));
		Assert.Null(IndexPool.Of((string?)null));
		Assert.Empty(IndexPool.Of((string[]?)null));
		Assert.True(IndexPool.Count <= IndexPool.MaxEntries * 3);
	}

	[Fact]
	public void Trim_hands_back_the_large_object_heap_buffers_a_load_leaves()
	{
		// what an index load and save leave: large buffers, dropped, still committed until a compacting collection
		var keep = new List<byte[]>();
		for (var i = 0; i < 20; i++)
		{
			keep.Add(new byte[8 * 1024 * 1024]);
			keep[i][0] = 1;
		}

		var before = GC.GetGCMemoryInfo().TotalCommittedBytes;
		keep.Clear();
		keep = null!;

		var result = MemoryTrim.Run(workingSet: false);

		Assert.True(result.CommittedAfter < result.CommittedBefore - 100L * 1024 * 1024,
			$"committed {result.CommittedBefore >> 20} -> {result.CommittedAfter >> 20} MB (before the buffers were dropped: {before >> 20} MB)");
	}
}

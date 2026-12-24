using System.Xml.Linq;

namespace FluentFin.Tests;

/// <summary>
/// Nixie 1.23.4 (native memory): the app's manifest asks Windows for the segment heap.
/// <para>Measured on 1.23.3 (Debug x64, a fake server): with Windows' older heap the memory the app's own heap holds grew with
/// every page opened and every play, while the bytes in use stayed level. The heap kept what was freed (free blocks it never
/// gave back to Windows): 0.5 to 1.4 MB per Settings visit, and about 180 MB more held after 20 plays with the player in the
/// app's own process. With the segment heap the same runs gave 0.13 to 0.15 MB per visit, no growth across plays, and a start
/// about 80 MB lower.</para>
/// Windows reads the setting from the manifest inside the exe when the process starts (Windows 10 2004 and later; older ones
/// ignore it), so nothing at run time can turn it on: these tests are what keeps the line there.
/// </summary>
public sealed class ProcessHeapTests
{
	private static readonly XNamespace s_asm3 = "urn:schemas-microsoft-com:asm.v3";
	private static readonly XNamespace s_settings2020 = "http://schemas.microsoft.com/SMI/2020/WindowsSettings";

	private static string AppFile(string name) => Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", name);

	[Fact]
	public void TheManifest_AsksForTheSegmentHeap()
	{
		var manifest = XDocument.Load(AppFile("app.manifest"));

		var settings = manifest.Root!.Elements(s_asm3 + "application").Elements(s_asm3 + "windowsSettings").ToList();
		Assert.Single(settings);

		// in the namespace Windows reads it from: the same word anywhere else is ignored without a word
		var heap = settings[0].Elements(s_settings2020 + "heapType").ToList();
		Assert.Single(heap);
		Assert.Equal("SegmentHeap", heap[0].Value);

		// and no second heapType in another namespace beside it
		Assert.Single(manifest.Descendants(), x => x.Name.LocalName == "heapType");
	}

	[Fact]
	public void TheApp_IsBuiltWithThatManifest()
	{
		var project = XDocument.Load(AppFile("FluentFin.csproj"));

		var named = project.Descendants("ApplicationManifest").Select(x => x.Value.Trim()).ToList();
		Assert.Equal(["app.manifest"], named);
	}
}

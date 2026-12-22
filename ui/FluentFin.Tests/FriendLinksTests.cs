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
}

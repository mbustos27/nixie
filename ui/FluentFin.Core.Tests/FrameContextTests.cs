using FluentFin.Core.Mpv;

namespace FluentFin.Core.Tests;

public sealed class FrameContextTests
{
	[Fact]
	public void TheContextsTextHidesTheStreamAddressAndItsToken()
	{
		var text = new FrameContext(true, "http://qa.test:8096/Videos/abc/stream?static=true&ApiKey=SECRET", false, false).ToString();
		Assert.DoesNotContain("SECRET", text);
		Assert.DoesNotContain("qa.test", text);
		Assert.DoesNotContain("ApiKey", text);
	}
}

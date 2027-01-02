using FluentFin.Mpv;

namespace FluentFin.Tests.Mpv;

/// <summary>
/// Nixie 1.26: mpv says its swap chain once, as soon as it has one. Its events began before <see cref="MpvCompositionVideo"/> listened, so on a
/// busy PC (the release's own check, 2027-01-02) that was lost: 78 seconds of a film with a black picture.
/// </summary>
public sealed class MpvCoreStartTests
{
	[VendoredLibmpvFact]
	public async Task WhatMpvSaysBeforeAnyoneListens_IsHeardOnceTheEventsStart()
	{
		using var core = MpvInProcessCore.Create(new ListLogger<MpvCoreStartTests>(), null, [("d3d11-composition-size", "640x360"), ("ao", "null")]);
		for (var i = 0; i < 50 && core.CurrentSwapChain() == 0; i++)
		{
			await Task.Delay(100);
		}

		Assert.NotEqual(0, core.CurrentSwapChain());
		await Task.Delay(300); // its event is out by now

		var heard = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
		core.SwapChainChanged += (_, swapChain) =>
		{
			if (swapChain != 0)
			{
				heard.TrySetResult(swapChain);
			}
		};
		core.Start();
		Assert.Equal(core.CurrentSwapChain(), await heard.Task.WaitAsync(TimeSpan.FromSeconds(5)));
	}

	[VendoredLibmpvFact]
	public void ACoreThatNeverStarted_EndsAllTheSame()
	{
		var core = MpvInProcessCore.Create(new ListLogger<MpvCoreStartTests>(), null, [("vo", "null"), ("ao", "null")]);
		core.Dispose();
	}

	[Fact]
	public void TheVideo_ListensToItsCore_BeforeTheCoreStarts()
	{
		var code = File.ReadAllText(Path.Combine(FlyleafEngineTests.RepoRoot, "FluentFin", "Mpv", "MpvCompositionVideo.cs"));
		var start = code.IndexOf("core.Start();", StringComparison.Ordinal);
		Assert.True(start > 0);
		foreach (var listens in (string[])["_core = core;", "core.SwapChainChanged += OnSwapChainChanged;", "core.ShutDown += OnShutDown;", "core.VideoAspectChanged += OnVideoAspectChanged;"])
		{
			Assert.InRange(code.IndexOf(listens, StringComparison.Ordinal), 1, start);
		}
	}
}

using System.Runtime.CompilerServices;
using FluentFin.Core;
using FluentFin.Helpers;

namespace FluentFin.Tests;

/// <summary>
/// 1.22 (S3, S4): the network the tests are on. A saved sign-in goes by itself to an unencrypted local address only on the
/// network that address was saved on, so the fixtures' saved servers are saved on <see cref="Name"/> and every test is on it,
/// whatever this PC is connected to. A test of another network sets <see cref="SavedServerExtensions.NetworkForTests"/> (its
/// own flow only).
/// </summary>
internal static class TestNetwork
{
	public const string Name = "test-net";

	public static readonly NetworkFacts Home = new(true, [Name]);

	[ModuleInitializer]
	internal static void Use() => SavedServerExtensions.NetworkWhenTesting = Home;
}

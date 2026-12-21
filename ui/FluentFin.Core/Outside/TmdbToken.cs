using System.Security.Cryptography;
using System.Text.Json;
using FluentFin.Core.Contracts.Services;

namespace FluentFin.Core.Outside;

/// <summary>
/// 1.7 trending: the user's own TMDb API Read Access Token for "TMDb trending" (each user brings their own: the roadmap's
/// "Decided for 1.6 and 1.7"). Kept on this PC in the settings file, encrypted with Windows DPAPI for the current Windows
/// user (with the settings' own entropy, as saved passwords are), so another Windows account or PC can't read it (DPAPI is
/// Windows': elsewhere nothing is kept).
/// <para>
/// It is never logged and never put in an address: the only way out is <see cref="TmdbLists.Headers"/>, as
/// <c>Authorization: Bearer</c>. <see cref="ToString"/> says whether one is kept, never what it is.
/// </para>
/// </summary>
public sealed class TmdbToken(ILocalSettingsService settings)
{
	/// <summary>The settings entry: the token's DPAPI-protected bytes, or null when there is none (<see cref="Settings.SettingKeys.TmdbReadAccessToken"/>).</summary>
	public static string SettingName => Settings.SettingKeys.TmdbReadAccessToken.Name;

	/// <summary>Raised when the token is saved or cleared (Settings shows "Saved", the source reads it again).</summary>
	public event EventHandler? Changed;

	/// <summary>Whether a token is kept that this Windows user can read.</summary>
	public bool HasToken => Read() is not null;

	// 1.10 trailer (B11)
	/// <summary>
	/// Whether a token is kept at all (the settings entry has bytes), without decrypting it: the Trailer button's draw reads this
	/// (a page draw never decrypts); a press then reads the token itself (<see cref="Read"/>).
	/// </summary>
	public bool IsKept => CanKeep && Protected() is { Length: > 0 };
	// end 1.10 trailer

	/// <summary>The token, or null: none kept, or one this Windows user can't decrypt (another account's, another PC's).</summary>
	public string? Read()
	{
		if (!CanKeep || Protected() is not { Length: > 0 } bytes)
		{
			return null;
		}

		try
		{
			var token = Unseal(bytes).Trim();
			return token.Length == 0 ? null : token;
		}
		catch (CryptographicException)
		{
			return null;
		}
	}

	/// <summary>
	/// Keeps <paramref name="token"/> (trimmed) in place of the one kept; a blank one clears it. Returns what's wrong with it
	/// in plain words (<see cref="TmdbLists.TokenProblem"/>) and keeps nothing then.
	/// </summary>
	public string? Save(string? token)
	{
		var t = token?.Trim() ?? "";
		if (t.Length == 0)
		{
			Clear();
			return null;
		}

		if (TmdbLists.TokenProblem(t) is { } problem)
		{
			return problem;
		}

		if (!CanKeep)
		{
			return "Keeping a token needs Windows.";
		}

		settings.SaveSetting(SettingName, Seal(t));
		Changed?.Invoke(this, EventArgs.Empty);
		return null;
	}

	/// <summary>Forgets the token.</summary>
	public void Clear()
	{
		if (settings.ReadSettingRaw(SettingName) is null)
		{
			return;
		}

		settings.SaveSetting<byte[]?>(SettingName, null);
		Changed?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>
	/// Tests only, where there is no DPAPI (Linux): what stands in for it, so the tests of what a kept token does run there too.
	/// The app never sets it, so off Windows it still keeps nothing.
	/// </summary>
	internal (Func<string, byte[]> Protect, Func<byte[], string> Unprotect)? StandIn { get; init; }

	private bool CanKeep => OperatingSystem.IsWindows() || StandIn is not null;

	private byte[] Seal(string token) =>
		StandIn is { } standIn ? standIn.Protect(token)
			: OperatingSystem.IsWindows() ? token.Protect(settings.GetEntropyBytes()) : throw new PlatformNotSupportedException();

	private string Unseal(byte[] bytes) =>
		StandIn is { } standIn ? standIn.Unprotect(bytes)
			: OperatingSystem.IsWindows() ? bytes.Unprotect(settings.GetEntropyBytes()) : throw new PlatformNotSupportedException();

	private byte[]? Protected()
	{
		try
		{
			return settings.ReadSettingRaw(SettingName)?.Deserialize<byte[]>();
		}
		catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
		{
			return null;
		}
	}

	/// <summary>Never the token: "TMDb token: kept" or "TMDb token: none".</summary>
	public override string ToString() => HasToken ? "TMDb token: kept" : "TMDb token: none";
}

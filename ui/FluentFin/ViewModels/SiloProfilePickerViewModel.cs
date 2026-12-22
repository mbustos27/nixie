using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Core.Services;
using Microsoft.Extensions.Logging;

namespace FluentFin.ViewModels;

/// <summary>Nixie 1.11 (silo, S1): a profile picked in "Who's watching", with its PIN's proof (never shown or logged).</summary>
public sealed record SiloProfilePick(SiloProfile Profile, string? ProfileToken)
{
	public override string ToString() => $"SiloProfilePick {{ profile: {(Profile.IsPrimary ? "primary" : "another")}, proof: {ProfileToken is { Length: > 0 }} }}";
}

/// <summary>Nixie 1.11 (silo, S1): one row of "Who's watching": the profile, and whether it is the one in use.</summary>
public sealed record SiloProfileChoice(SiloProfile Profile, bool IsCurrent)
{
	/// <summary>What the row says (and Narrator reads): the name, "PIN" for a PIN profile, "in use" for the current one.</summary>
	public string Label => (Profile.Name.Trim() is { Length: > 0 } name ? name : "Profile") + (Profile.HasPin ? ", PIN" : "") + (IsCurrent ? ", in use" : "");

	public override string ToString() => Label;
}

/// <summary>
/// Nixie 1.11 (silo, S1, B9 on the desktop): "Who's watching" (Account > Switch profile): the account's profiles (listed with the account's
/// session, no new sign-in), a PIN profile's PIN checked once per press (never retried by itself: five wrong ones lock the profile for five
/// minutes), and the pick handed back for the switch. The one in use is marked and picking it changes nothing.
/// </summary>
public partial class SiloProfilePickerViewModel(SiloSessions sessions, string key, string? currentProfileId, ILogger? logger = null) : ObservableObject
{
	public const string NoneListed = "Nixie couldn't list this account's profiles. Try again; if it keeps happening, the app's log has the details.";

	public const string EnterPin = "Enter this profile's PIN.";

	/// <summary>1.21.1 (S1): Silo no longer takes the proof of the profile in use: its PIN is asked for here, in place.</summary>
	public const string PinAgain = "Silo needs this profile's PIN again. Enter it to keep using this profile.";

	// 1.21.1 (S1): the profile in use was "nothing to switch", with no PIN box, so a profile whose proof Silo stopped taking was stuck
	// on every page; the way out was another profile and back, or signing out
	private readonly bool _proofRefused = sessions.ProofRefused(key);

	public ObservableCollection<SiloProfileChoice> Profiles { get; } = [];

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ShowPin), nameof(CanContinue))]
	public partial SiloProfileChoice? Selected { get; set; }

	/// <summary>Held only while the dialog is open: sent once per press, never saved or logged.</summary>
	[ObservableProperty]
	public partial string Pin { get; set; } = "";

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CanContinue))]
	public partial bool IsBusy { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasError))]
	public partial string ErrorMessage { get; set; } = "";

	public bool HasError => ErrorMessage.Length > 0;

	public bool ShowPin => Selected is { Profile.HasPin: true } choice && (!choice.IsCurrent || _proofRefused);

	public bool CanContinue => !IsBusy && Selected is not null;

	/// <summary>Lists the profiles (the one in use selected). False, said, when they couldn't be listed.</summary>
	public async Task<bool> LoadAsync(CancellationToken cancellationToken = default)
	{
		IsBusy = true;
		ErrorMessage = "";
		try
		{
			var profiles = await sessions.ProfilesAsync(key, cancellationToken);
			Profiles.Clear();
			foreach (var profile in profiles)
			{
				Profiles.Add(new SiloProfileChoice(profile, profile.Id == currentProfileId));
			}

			Selected = Profiles.FirstOrDefault(x => x.IsCurrent) ?? Profiles.FirstOrDefault();
			if (Profiles.Count == 0)
			{
				ErrorMessage = NoneListed;
				return false;
			}

			if (_proofRefused && Selected is { IsCurrent: true })
			{
				ErrorMessage = PinAgain;
			}

			return true;
		}
		catch (SiloException ex)
		{
			logger?.LogWarning("[silo] Who's watching: the profiles couldn't be listed ({Failure} {Status})", ex.Failure, ex.Status);
			ErrorMessage = ex.Failure == SiloFailure.UpgradeRequired ? SiloContract.UpdateNixieSignedIn : NoneListed;
			return false;
		}
		finally
		{
			IsBusy = false;
		}
	}

	/// <summary>
	/// Continue: the pick, once its PIN is checked (one check per press); null with <see cref="ErrorMessage"/> set when it can't be used yet
	/// (no PIN typed, a wrong one, the profile locked), and null with no message for the profile already in use (nothing to switch).
	/// </summary>
	public async Task<SiloProfilePick?> ConfirmAsync(CancellationToken cancellationToken = default)
	{
		if (IsBusy || Selected is not { } choice)
		{
			return null;
		}

		ErrorMessage = "";
		if (choice.IsCurrent && !_proofRefused)
		{
			return null;
		}

		if (!choice.Profile.HasPin)
		{
			return new SiloProfilePick(choice.Profile, null);
		}

		var pin = Pin;
		if (pin.Length == 0)
		{
			ErrorMessage = EnterPin;
			return null;
		}

		IsBusy = true;
		try
		{
			var check = await sessions.CheckPinAsync(key, choice.Profile.Id, pin, cancellationToken);
			if (!check.Valid)
			{
				ErrorMessage = SiloSignInViewModel.WrongPin;
				return null;
			}

			return new SiloProfilePick(choice.Profile, string.IsNullOrEmpty(check.ProfileToken) ? null : check.ProfileToken);
		}
		catch (SiloException ex)
		{
			logger?.LogWarning("[silo] Who's watching: the PIN check failed ({Failure} {Status})", ex.Failure, ex.Status);
			ErrorMessage = ex.Failure switch
			{
				SiloFailure.Busy => SiloSignInViewModel.PinRefused(ex), // 1.12.3: the lockout (429), or Silo too busy to check (503)
				SiloFailure.UpgradeRequired => SiloContract.UpdateNixieSignedIn,
				SiloFailure.Unreachable => "Can't reach Silo right now. Check that this PC can reach it (VPN, firewall), then try again.",
				_ => "Silo couldn't check the PIN. Try again; if it keeps happening, the app's log has the details.",
			};
			return null;
		}
		finally
		{
			Pin = "";
			IsBusy = false;
		}
	}
}

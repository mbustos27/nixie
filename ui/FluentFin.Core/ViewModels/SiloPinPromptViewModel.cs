using CommunityToolkit.Mvvm.ComponentModel;
using FluentFin.Core.Services;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.ViewModels;

/// <summary>
/// Nixie 1.22 (the review of 1.21.1's S1, Major 1): the prompt that opens when Silo asks for the profile's PIN again
/// (<see cref="SiloPinGate"/>): the PIN of the profile in use, checked once per Continue and never by itself (five wrong ones lock the
/// profile for five minutes), and its new proof put in place of the refused one (<see cref="SiloSessions.RenewProofAsync"/>: the same
/// session and profile, so no page is left). The PIN is held only while the prompt is open; neither it nor the proof is logged or said.
/// </summary>
public partial class SiloPinPromptViewModel(SiloSessions sessions, SiloProofRefusal refusal, ILogger? logger = null) : ObservableObject
{
	/// <summary>"Kid needs its PIN again".</summary>
	public string Title { get; } = SiloPinWords.NeedsPinAgain(refusal.ProfileName);

	public string Body { get; } = SiloPinWords.PromptBody;

	/// <summary>Held only while the prompt is open: sent once per press, never saved or logged.</summary>
	[ObservableProperty]
	public partial string Pin { get; set; } = "";

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CanContinue))]
	public partial bool IsBusy { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasError))]
	public partial string ErrorMessage { get; set; } = "";

	public bool HasError => ErrorMessage.Length > 0;

	public bool CanContinue => !IsBusy;

	/// <summary>How many times the PIN was sent to Silo (tests: once per press, never by itself).</summary>
	public int Checks { get; private set; }

	/// <summary>
	/// Continue: the PIN checked once; true when its proof is in use (the prompt closes). False with <see cref="ErrorMessage"/> set when
	/// it isn't (no PIN typed, a wrong one, the profile locked, Silo not reached): the prompt stays, and nothing is tried again by itself.
	/// </summary>
	public async Task<bool> ConfirmAsync(CancellationToken cancellationToken = default)
	{
		if (IsBusy)
		{
			return false;
		}

		ErrorMessage = "";
		var pin = Pin;
		if (pin.Length == 0)
		{
			ErrorMessage = SiloPinWords.EnterPin;
			return false;
		}

		IsBusy = true;
		try
		{
			Checks++;
			var check = await sessions.CheckPinAsync(refusal.Key, refusal.ProfileId, pin, cancellationToken);
			if (!check.Valid)
			{
				ErrorMessage = SiloPinWords.WrongPin;
				return false;
			}

			if (string.IsNullOrEmpty(check.ProfileToken))
			{
				logger?.LogWarning("[silo] the PIN prompt: Silo took the PIN but issued no proof");
				ErrorMessage = SiloPinWords.CouldNotCheck;
				return false;
			}

			if (!await sessions.RenewProofAsync(refusal.Key, refusal.ProfileId, check.ProfileToken, cancellationToken))
			{
				ErrorMessage = SiloPinWords.NotInUse;
				return false;
			}

			return true;
		}
		catch (SiloException ex)
		{
			logger?.LogWarning("[silo] the PIN prompt: the check failed ({Failure} {Status})", ex.Failure, ex.Status);
			ErrorMessage = ex.Failure switch
			{
				_ when ex.Code == "no_session" => SiloPinWords.NotInUse, // signed out, or another profile, while the prompt was open
				SiloFailure.Busy => ex.Status == 503 ? SiloPinWords.Busy : SiloPinWords.Locked(ex.RetryAfter), // the lockout is a 429
				SiloFailure.UpgradeRequired => SiloContract.UpdateNixieSignedIn,
				SiloFailure.Unreachable => SiloPinWords.Unreachable,
				_ => SiloPinWords.CouldNotCheck,
			};
			return false;
		}
		catch (OperationCanceledException)
		{
			return false; // the prompt was closed while Silo checked
		}
		finally
		{
			Pin = "";
			IsBusy = false;
		}
	}
}

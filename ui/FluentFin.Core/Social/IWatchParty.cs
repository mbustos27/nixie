namespace FluentFin.Core.Social;

/// <summary>What a party is doing, for the bar every page shows.</summary>
public enum PartyStage { None, Inviting, Connecting, WaitingForTitle, Starting, TitleMissing, AskToSwitch, Watching, Holding, Reconnecting, Ended }

/// <summary>The party as a screen shows it now. Texts are ready to show; a title is named only when this profile may see it.</summary>
/// <param name="Line">What is happening: "Waiting for Sam to start something."</param>
/// <param name="Detail">A second, quieter line (the title, how far apart), or empty.</param>
/// <param name="Action">The one button beside Leave ("Watch it too"), or empty.</param>
public sealed record PartyView(PartyStage Stage, string With, string Line, string Detail, string Action, bool CanLeave)
{
	public static readonly PartyView None = new(PartyStage.None, "", "", "", "", false);
}

/// <summary>The party for the window: read it, listen, and press its two buttons. Events come on any thread; nothing here throws.</summary>
public interface IWatchParty
{
	PartyView Now { get; }

	event Action? Changed;

	/// <summary>The button named by <see cref="PartyView.Action"/>.</summary>
	Task ActAsync();

	void Leave();
}

/// <summary>Starts a found title in the app's player at a position; false when it couldn't. The app gives it, tests fake it.</summary>
public interface IWatchStarter
{
	/// <param name="still">Asked on the window's thread right before the player opens: false once the party moved on, was left, or another profile is in.</param>
	Task<bool> StartAsync(FoundTitle title, TimeSpan position, bool paused, Func<bool> still);

	/// <summary>Something the party didn't start is playing.</summary>
	bool BusyWithOther { get; }
}

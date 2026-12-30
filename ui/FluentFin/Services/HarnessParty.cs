using FluentFin.Core.Social;

namespace FluentFin.Services;

/// <summary>
/// Nixie 1.23.12, dev builds only (a release package's build leaves this file out, FluentFin.csproj): a watch party for the off-screen harness's look at
/// the bar in every state: <see cref="Variable"/> names a file whose lines are the view (stage, who, line, detail, action, can leave). The file is read again
/// as it changes; its buttons' presses are written beside it (".pressed").
/// </summary>
internal sealed class HarnessParty : IWatchParty, IDisposable
{
	public const string Variable = "NIXIE_HARNESS_PARTY";

	private readonly string _file;
	private readonly System.Threading.Timer _timer;
	private string _read = "";

	private HarnessParty(string file)
	{
		_file = file;
		_timer = new(_ => Read(), null, 0, 200);
	}

	public static HarnessParty? FromEnvironment() => Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } file ? new(file) : null;

	public PartyView Now { get; private set; } = PartyView.None;

	public event Action? Changed;

	internal static PartyView Parse(string text)
	{
		var l = text.ReplaceLineEndings("\n").Split('\n');
		return l.Length >= 6 && Enum.TryParse<PartyStage>(l[0], out var stage) ? new(stage, l[1], l[2], l[3], l[4], l[5] == "1") : PartyView.None;
	}

	private void Read()
	{
		try
		{
			var text = File.Exists(_file) ? File.ReadAllText(_file) : "";
			if (text == _read)
			{
				return;
			}

			_read = text;
			Now = Parse(text);
			Changed?.Invoke();
		}
		catch (IOException)
		{
			// being written: the next look has it
		}
	}

	public Task ActAsync() => File.AppendAllTextAsync(_file + ".pressed", "act\n");

	public void Leave() => File.AppendAllText(_file + ".pressed", "leave\n");

	public void Dispose() => _timer.Dispose();
}

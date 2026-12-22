using FluentFin.Core;
using FluentFin.Core.Services;
using FluentFin.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FluentFin.Dialogs;

/// <summary>
/// Nixie 1.10 (silo, B0): "Sign in to Silo too" (Settings, the server's details): Silo's own address (the one the server was added from,
/// when known), then 2a's native sign-in (a name and password, or a code entered on another device; the profile, a PIN one's PIN), kept beside
/// the Jellyfin sign-in in use, which stays as it is (<see cref="SiloSignInViewModel.BeginAlongside"/>). Cancel, Escape or closing ends
/// whatever is under way (a code withdrawn, a native session ended). Built in code: one dialog, its states shown as the sign-in's are.
/// </summary>
public static class SiloSignInDialog
{
	public const string NotSilo = "That address didn't answer as Silo's own. Check it (it's the address Silo's own apps and web page use), then try again.";

	/// <summary>
	/// Shows the dialog; true when a native session was kept. <paramref name="jellyfinUser"/>: the Jellyfin user signed in as (the layer's
	/// name, "name#profile" or the account's): B2's review, the native session is kept only for its account and profile, and the Username
	/// box starts with it.
	/// </summary>
	public static async Task<bool> ShowAsync(XamlRoot? root, string siloAddress, string? jellyfinUser, Func<SiloKept, Task> keep, Func<string, SiloConnectInfo, bool> sameServer,
		SiloBudget budget, Microsoft.Extensions.Logging.ILogger<SiloSignInViewModel>? logger = null)
	{
		if (root is null)
		{
			return false;
		}

		var vm = new SiloSignInViewModel(App.GetService<FluentFin.Core.Contracts.Services.IJellyfinAuthenticationService>(), logger);
		var kept = false;
		var address = new TextBox { Header = "Silo address", PlaceholderText = "https://silo.example.com", Text = siloAddress, InputScope = Url() };
		AutomationProperties.SetName(address, "Silo address");
		var check = new Button { Content = "Continue", HorizontalAlignment = HorizontalAlignment.Right };
		AutomationProperties.SetName(check, "Continue");
		var addressStep = new StackPanel { Spacing = 10, Children = { address, check } };

		// once checked, the address it signs in at, as the Add server panel shows it
		var where = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.8 };
		var username = new TextBox { Header = "Username" };
		AutomationProperties.SetName(username, "Silo username");
		var password = new PasswordBox { Header = "Password" };
		AutomationProperties.SetName(password, "Silo password");
		var useCode = new Button { Content = "Use a code instead" };
		AutomationProperties.SetName(useCode, "Use a code instead");
		var signIn = new Button { Content = "Sign in", Style = Find("NixiePrimaryButtonStyle") };
		AutomationProperties.SetName(signIn, "Sign in");
		var form = new StackPanel { Spacing = 10, Children = { username, password, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right, Children = { useCode, signIn } } } };

		var code = new TextBlock { FontSize = 32, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, IsTextSelectionEnabled = true };
		AutomationProperties.SetLiveSetting(code, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
		var link = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap };
		var codeStep = new StackPanel
		{
			Spacing = 6,
			Children = { code, new TextBlock { Text = "On a device that's signed in to Silo, open this address and enter the code:", TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center }, link },
		};

		var profiles = new ComboBox { Header = "Profile", DisplayMemberPath = "Name", HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = vm.Profiles };
		AutomationProperties.SetName(profiles, "Profile");
		var pin = new PasswordBox { Header = "PIN" };
		AutomationProperties.SetName(pin, "Profile PIN");
		var go = new Button { Content = "Continue", HorizontalAlignment = HorizontalAlignment.Right, Style = Find("NixiePrimaryButtonStyle") };
		AutomationProperties.SetName(go, "Continue with this profile");
		var profileStep = new StackPanel { Spacing = 10, Children = { profiles, pin, go } };

		var ring = new ProgressRing { Width = 16, Height = 16, IsActive = false };
		var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
		AutomationProperties.SetLiveSetting(status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
		FluentFin.UI.Core.Live.Watch(code, status); // 1.22 (accessibility, DL-1): the code and each step are said as they change (the error bar says itself)
		var busy = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { ring, status } };
		var error = new InfoBar { Severity = InfoBarSeverity.Warning, IsClosable = false, IsOpen = false };
		AutomationProperties.SetLiveSetting(error, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);

		var dialog = new ContentDialog
		{
			Title = "Sign in to Silo too",
			// one size from its first step to its last (design rule: views open at their final size, with no jump between steps)
			Content = new StackPanel { Spacing = 12, MinWidth = 380, MinHeight = 300, Children = { addressStep, where, form, codeStep, profileStep, busy, error } },
			CloseButtonText = "Cancel",
			DefaultButton = ContentDialogButton.None,
			XamlRoot = root,
		};
		if (root.Content is FrameworkElement content)
		{
			dialog.RequestedTheme = content.ActualTheme;
		}

		var detecting = false;
		var addressError = "";

		void Show()
		{
			addressStep.Visibility = Visible(!vm.IsOpen);
			where.Visibility = Visible(vm.IsOpen);
			where.Text = vm.SiloAddress;
			check.IsEnabled = !detecting && address.Text.Trim().Length > 0;
			address.IsEnabled = !detecting;
			form.Visibility = Visible(vm.IsOpen && vm.ShowForm);
			codeStep.Visibility = Visible(vm.IsOpen && vm.ShowCode);
			code.Text = vm.UserCode;
			AutomationProperties.SetName(code, vm.SpokenCode);
			link.Text = vm.VerificationUri;
			profileStep.Visibility = Visible(vm.IsOpen && vm.ChoosingProfile);
			pin.Visibility = Visible(vm.ShowPin);
			profiles.SelectedItem = vm.SelectedProfile;
			signIn.IsEnabled = vm.SignInCommand.CanExecute(null);
			useCode.IsEnabled = vm.UseCodeCommand.CanExecute(null);
			go.IsEnabled = vm.ContinueCommand.CanExecute(null);
			var working = detecting || vm.IsBusy;
			ring.IsActive = working;
			busy.Visibility = Visible(working);
			status.Text = detecting ? "Checking the address…" : vm.StatusText;
			var message = vm.IsOpen ? vm.ErrorMessage : addressError;
			error.Message = message;
			error.IsOpen = message.Length > 0;
		}

		vm.PropertyChanged += (_, _) => dialog.DispatcherQueue.TryEnqueue(Show);
		vm.FocusRequested += (_, target) => dialog.DispatcherQueue.TryEnqueue(() => (target switch
		{
			"profile" => (Control)profiles,
			"code" => useCode,
			_ => username,
		}).Focus(FocusState.Programmatic));
		address.TextChanged += (_, _) => Show();
		username.TextChanged += (_, _) => vm.Username = username.Text;
		password.PasswordChanged += (_, _) => vm.Password = password.Password;
		pin.PasswordChanged += (_, _) => vm.Pin = pin.Password;
		profiles.SelectionChanged += (_, _) => vm.SelectedProfile = profiles.SelectedItem as SiloProfile;
		signIn.Click += (_, _) => vm.SignInCommand.Execute(null);
		useCode.Click += (_, _) => vm.UseCodeCommand.Execute(null);
		go.Click += (_, _) => vm.ContinueCommand.Execute(null);
		password.KeyDown += (_, e) =>
		{
			if (e.Key == Windows.System.VirtualKey.Enter && vm.SignInCommand.CanExecute(null))
			{
				vm.SignInCommand.Execute(null);
			}
		};
		check.Click += async (_, _) =>
		{
			var text = address.Text.Trim();
			addressError = "";
			if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length > 0)
			{
				addressError = $"“{text}” is not a full address. Start it with http:// or https://.";
				Show();
				return;
			}

			detecting = true;
			Show();
			bool silo;
			try
			{
				using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(10));
				silo = await SiloSignInViewModel.Detect(text, bound.Token);
			}
			catch (OperationCanceledException)
			{
				silo = false;
			}
			finally
			{
				detecting = false;
			}

			if (!silo)
			{
				addressError = NotSilo;
				Show();
				return;
			}

			vm.BeginAlongside(text, jellyfinUser, async session =>
			{
				await keep(session);
				kept = true;
			}, info => sameServer(text, info), budget);
			if (username.Text.Trim().Length == 0 && !string.IsNullOrWhiteSpace(jellyfinUser))
			{
				username.Text = jellyfinUser.Trim(); // its account and profile, as the sign-in takes them ("name#profile"); TextChanged tells vm
			}

			password.Password = "";
			pin.Password = "";
			Show();
			// after the sign-in's own "username" focus (queued by Begin): the password, when the name is in already
			dialog.DispatcherQueue.TryEnqueue(() => (username.Text.Trim().Length > 0 ? (Control)password : username).Focus(FocusState.Programmatic));
		};
		vm.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName == nameof(SiloSignInViewModel.IsOpen) && !vm.IsOpen && kept)
			{
				dialog.DispatcherQueue.TryEnqueue(() => dialog.Hide()); // a lambda: a WinRT object's method group can't be marshalled as the handler (InvalidCastException, the first alongside harness run)
			}
		};
		dialog.Closing += (_, _) =>
		{
			if (!kept)
			{
				_ = vm.LeaveAsync(); // a code withdrawn, a native session not kept ended
			}
		};
		Show();
		try
		{
			await dialog.ShowAsync();
		}
		catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
		{
			// another dialog is open (only one can be)
			await vm.LeaveAsync();
			return false;
		}

		return kept;
	}

	private static Visibility Visible(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

	private static Style? Find(string key) => Application.Current.Resources.TryGetValue(key, out var style) ? style as Style : null;

	private static Microsoft.UI.Xaml.Input.InputScope Url() => new() { Names = { new Microsoft.UI.Xaml.Input.InputScopeName(Microsoft.UI.Xaml.Input.InputScopeNameValue.Url) } };
}

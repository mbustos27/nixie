using System;
using FluentFin.Core.Social;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace FluentFin.UI.Core;

/// <summary>
/// Nixie 1.21.1: pastes a code or a link into a one-line box. The box itself keeps only the first line of what is pasted, so a code that a chat or an email
/// had broken into lines arrived cut off.
/// </summary>
public static class CodePaste
{
	/// <summary>For a box's Paste event (Ctrl+V and its menu).</summary>
	public static async void OnPaste(object sender, TextControlPasteEventArgs e)
	{
		if (sender is not TextBox { IsReadOnly: false } box)
		{
			return;
		}

		e.Handled = true; // before the wait: after it the box has pasted by itself
		try
		{
			var view = Clipboard.GetContent();
			if (view.Contains(StandardDataFormats.Text))
			{
				Insert(box, await view.GetTextAsync());
			}
		}
		catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
		{
			// another program holds the clipboard: nothing is pasted, as when the box does it
		}
	}

	/// <summary>Puts the text where the selection is, whole and on one line.</summary>
	public static void Insert(TextBox box, string text)
	{
		var code = PastedCode.Join(text);
		var at = box.SelectionStart;
		box.SelectedText = code;
		box.Select(at + code.Length, 0);
	}
}

// Copyright (c) 2026 aa30d
//
// Permission is hereby granted, free of charge, to any person obtaining a copy of this
// software and associated documentation files (the "Software"), to deal in the Software
// without restriction, including without limitation the rights to use, copy, modify, merge,
// publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons
// to whom the Software is furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all copies or
// substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED,
// INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR
// PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE
// FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
// OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER
// DEALINGS IN THE SOFTWARE.

using System;
using System.Threading.Tasks;

using Avalonia.Controls;

using ICSharpCode.ILSpy.AppEnv;

namespace ICSharpCode.ILSpy.Views
{
	/// <summary>
	/// Shows <see cref="Dialog"/>s inside a view, for platforms without top-level windows.
	/// </summary>
	public interface IDialogHost
	{
		void OpenDialog(Dialog dialog);

		void CloseDialog(Dialog dialog);
	}

	/// <summary>
	/// The content of a dialog, independent of what surrounds it: a <see cref="Window"/> on the
	/// desktop, or an overlay in the main view where the platform has no windows (see
	/// <see cref="IDialogHost"/>). The <c>Dialog*</c> size properties describe that surrounding, in
	/// the terms of the <see cref="Window"/> properties of the same name.
	/// </summary>
	public class Dialog : UserControl
	{
		Window? window;
		IDialogHost? host;
		TaskCompletionSource<object?>? hostedResult;

		public string? Title { get; set; }

		public double DialogWidth { get; set; } = double.NaN;

		public double DialogHeight { get; set; } = double.NaN;

		public double DialogMinWidth { get; set; }

		public double DialogMinHeight { get; set; }

		public double DialogMaxHeight { get; set; } = double.PositiveInfinity;

		public SizeToContent SizeToContent { get; set; } = SizeToContent.Manual;

		public bool CanResize { get; set; } = true;

		/// <summary>Raised once the dialog is on screen.</summary>
		public event EventHandler? Opened;

		public event EventHandler? Closed;

		/// <summary>Shows the dialog without an owner and without waiting for it.</summary>
		public void Show()
		{
			if (UiContext.DialogHost is { } dialogHost)
				OpenIn(dialogHost);
			else
				CreateWindow().Show();
		}

		public Task ShowDialog(TopLevel owner) => ShowDialog<object?>(owner);

		/// <summary>
		/// Shows the dialog modally and returns what it passed to <see cref="Close(object?)"/>, or
		/// the default value when it was dismissed otherwise.
		/// </summary>
		public async Task<TResult?> ShowDialog<TResult>(TopLevel owner)
		{
			if (owner is Window ownerWindow)
				return await CreateWindow().ShowDialog<TResult?>(ownerWindow);

			var dialogHost = UiContext.DialogHost
				?? throw new InvalidOperationException("There is no window and no view that could show the dialog.");
			return await OpenIn(dialogHost) is TResult result ? result : default;
		}

		public void Close() => Close(null);

		/// <summary>Closes the dialog. Does nothing when it is not shown.</summary>
		public void Close(object? result)
		{
			if (window != null)
			{
				window.Close(result);
				return;
			}
			if (host == null)
				return;
			host.CloseDialog(this);
			host = null;
			Closed?.Invoke(this, EventArgs.Empty);
			hostedResult?.TrySetResult(result);
		}

		/// <summary>Called by the <see cref="IDialogHost"/> when the dialog is on screen.</summary>
		internal void RaiseOpened() => Opened?.Invoke(this, EventArgs.Empty);

		/// <summary>The window showing the dialog, if there is one.</summary>
		internal Window? HostWindow => window;

		Task<object?> OpenIn(IDialogHost dialogHost)
		{
			hostedResult = new TaskCompletionSource<object?>();
			host = dialogHost;
			dialogHost.OpenDialog(this);
			return hostedResult.Task;
		}

		Window CreateWindow()
		{
			var created = new Window {
				Title = Title,
				MinWidth = DialogMinWidth,
				MinHeight = DialogMinHeight,
				MaxHeight = DialogMaxHeight,
				CanResize = CanResize,
				WindowStartupLocation = WindowStartupLocation.CenterOwner,
				ShowInTaskbar = false,
			};
			if (!double.IsNaN(DialogWidth))
				created.Width = DialogWidth;
			if (!double.IsNaN(DialogHeight))
				created.Height = DialogHeight;
			created.SizeToContent = SizeToContent;
			created.Content = this;
			created.Opened += (_, _) => RaiseOpened();
			created.Closed += (_, _) => {
				window = null;
				Closed?.Invoke(this, EventArgs.Empty);
			};
			window = created;
			return created;
		}
	}
}

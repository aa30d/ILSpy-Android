// Copyright (c) 2026 AlphaSierraPapa for the SharpDevelop Team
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
using System.Collections.Generic;

using global::Avalonia;
using global::Avalonia.Controls;
using global::Avalonia.Input;
using global::Avalonia.Input.Platform;
using global::Avalonia.Layout;
using global::Avalonia.Media;

using CommunityToolkit.Mvvm.Input;

namespace ICSharpCode.ILSpy.AppEnv
{
	/// <summary>
	/// Shown in place of the main window when startup fails before the dispatcher pump begins.
	/// Without this, a CompositionFailedException (e.g. an unresolvable plugin dependency)
	/// would propagate out of App.OnFrameworkInitializationCompleted and the process would
	/// die before <see cref="GlobalExceptionHandler"/> could surface a dialog.
	/// </summary>
	internal sealed class StartupErrorWindow : Window
	{
		public StartupErrorWindow(IList<ExceptionData> exceptions)
		{
			Title = "ILSpy -- startup failed";
			Width = 720;
			Height = 480;
			WindowStartupLocation = WindowStartupLocation.CenterScreen;

			var view = new StartupErrorView(exceptions, Close);
			Content = view;

			KeyBindings.Add(new KeyBinding {
				Gesture = new KeyGesture(Key.C, KeyModifiers.Control),
				Command = new RelayCommand(view.Copy, () => !view.HasSelectedText),
			});
			KeyBindings.Add(new KeyBinding {
				Gesture = new KeyGesture(Key.Escape),
				Command = new RelayCommand(Close),
			});
		}
	}

	/// <summary>
	/// The report of a failed startup: the content of <see cref="StartupErrorWindow"/>, and the main
	/// view itself on platforms without windows.
	/// </summary>
	internal sealed class StartupErrorView : UserControl
	{
		readonly string clipboardText = StartupExceptions.Format();
		readonly TextBox details;

		/// <param name="exit">Ends the application; null where the system does that.</param>
		public StartupErrorView(IList<ExceptionData> exceptions, Action? exit = null)
		{
			Bind(BackgroundProperty, this.GetResourceObservable("ILSpy.WindowBackground").ToBinding());
			Bind(ForegroundProperty, this.GetResourceObservable("ILSpy.WindowForeground").ToBinding());

			details = new TextBox {
				IsReadOnly = true,
				AcceptsReturn = true,
				TextWrapping = TextWrapping.NoWrap,
				FontFamily = new FontFamily("Consolas, Menlo, Monospace"),
				FontSize = 12,
				Text = clipboardText,
			};

			var summary = new TextBlock {
				Margin = new Thickness(0, 0, 0, 8),
				FontWeight = FontWeight.Bold,
				TextWrapping = TextWrapping.Wrap,
				Text = exceptions.Count == 1
					? "ILSpy could not start because of a startup error."
					: $"ILSpy could not start: {exceptions.Count} startup errors occurred.",
			};

			var copy = new Button { Content = "Copy" };
			copy.Click += (_, _) => Copy();

			var buttons = new StackPanel {
				Orientation = Orientation.Horizontal,
				HorizontalAlignment = HorizontalAlignment.Right,
				Margin = new Thickness(0, 8, 0, 0),
				Spacing = 8,
				Children = { copy },
			};
			if (exit != null)
			{
				var exitButton = new Button { Content = "Exit", IsDefault = true };
				exitButton.Click += (_, _) => exit();
				buttons.Children.Add(exitButton);
			}

			var grid = new Grid {
				Margin = new Thickness(12),
				RowDefinitions = new RowDefinitions("Auto,*,Auto"),
			};
			Grid.SetRow(summary, 0);
			Grid.SetRow(details, 1);
			Grid.SetRow(buttons, 2);
			grid.Children.Add(summary);
			grid.Children.Add(details);
			grid.Children.Add(buttons);

			Content = grid;
		}

		public bool HasSelectedText => !string.IsNullOrEmpty(details.SelectedText);

		public void Copy()
		{
			var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
			if (clipboard != null)
				_ = clipboard.SetTextAsync(clipboardText);
		}
	}
}

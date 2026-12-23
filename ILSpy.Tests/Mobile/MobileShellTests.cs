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
using Avalonia.Headless.NUnit;
using Avalonia.Threading;

using AwesomeAssertions;

using ICSharpCode.ILSpy.AppEnv;
using ICSharpCode.ILSpy.Commands;
using ICSharpCode.ILSpy.Mobile;
using ICSharpCode.ILSpy.Search;
using ICSharpCode.ILSpy.ViewModels;
using ICSharpCode.ILSpy.Views;

using NUnit.Framework;

namespace ICSharpCode.ILSpy.Tests.Mobile;

/// <summary>
/// The view Android shows instead of the main window. A headless window stands in for the
/// activity's top level.
/// </summary>
[TestFixture]
public class MobileShellTests
{
	static async Task<(Window Host, MobileShell Shell, MainWindowViewModel ViewModel)> ShowAsync(double width = 400)
	{
		var viewModel = AppComposition.Current.GetExport<MainWindowViewModel>();
		var shell = new MobileShell(viewModel, AppComposition.Current.GetExport<ToolPaneRegistry>());
		var host = new Window { Width = width, Height = 800, Content = shell };
		host.Show();
		await Waiters.WaitForAsync(() => shell.Initialized.IsCompleted);
		await viewModel.AssemblyTreeModel.WaitForAssembliesAsync(1);
		Dispatcher.UIThread.RunJobs();
		host.Capture("shown");
		return (host, shell, viewModel);
	}

	[AvaloniaTest]
	public async Task A_Phone_Starts_With_The_Assembly_List_Alone()
	{
		var (_, shell, viewModel) = await ShowAsync();

		shell.ActivePane.Should().BeSameAs(viewModel.AssemblyTreeModel);
		shell.IsPaneVisible.Should().BeTrue();
		shell.IsDocumentVisible.Should().BeFalse("there is no room for both");
	}

	[AvaloniaTest]
	public async Task A_Tablet_Shows_Pane_And_Document_Side_By_Side()
	{
		var (_, shell, _) = await ShowAsync(width: 1000);

		shell.IsPaneVisible.Should().BeTrue();
		shell.IsDocumentVisible.Should().BeTrue();
	}

	[AvaloniaTest]
	public async Task Showing_A_Tool_Pane_Brings_It_In_Front_Of_The_Document()
	{
		var (_, shell, viewModel) = await ShowAsync();
		shell.ShowDocument();
		shell.IsPaneVisible.Should().BeFalse();

		viewModel.DockWorkspace.ShowSearchCommand.Execute(null);
		Dispatcher.UIThread.RunJobs();

		shell.ActivePane.Should().BeOfType<SearchPaneModel>();
		shell.IsPaneVisible.Should().BeTrue();
		shell.IsDocumentVisible.Should().BeFalse();
	}

	[AvaloniaTest]
	public async Task A_Dialog_Opens_And_Closes_Inside_The_Shell()
	{
		var (host, shell, _) = await ShowAsync();
		var dialog = new Dialog { Title = "Test", Content = new TextBlock { Text = "content" } };
		bool opened = false;
		dialog.Opened += (_, _) => opened = true;

		dialog.Show();
		Dispatcher.UIThread.RunJobs();
		opened.Should().BeTrue();
		TopLevel.GetTopLevel(dialog).Should().BeSameAs(TopLevel.GetTopLevel(shell), "the platform has no second window");
		host.Capture("dialog");

		bool closed = false;
		dialog.Closed += (_, _) => closed = true;
		dialog.Close("result");
		Dispatcher.UIThread.RunJobs();
		closed.Should().BeTrue();
		TopLevel.GetTopLevel(dialog).Should().BeNull();
	}

	[AvaloniaTest]
	public async Task The_Shell_Moves_To_A_New_Top_Level()
	{
		var (host, shell, viewModel) = await ShowAsync();
		shell.DetachFromParent();
		host.Close();

		var next = new Window { Width = 400, Height = 800, Content = shell };
		next.Show();
		Dispatcher.UIThread.RunJobs();

		UiContext.TopLevel.Should().BeSameAs(next);
		shell.IsPaneVisible.Should().BeTrue();
		shell.ActivePane.Should().BeSameAs(viewModel.AssemblyTreeModel);
		NativeMenu.GetMenu(next).Should().NotBeNull();
	}
}

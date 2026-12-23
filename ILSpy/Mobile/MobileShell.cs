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
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Platform;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

using ICSharpCode.ILSpy.AppEnv;
using ICSharpCode.ILSpy.AssemblyTree;
using ICSharpCode.ILSpy.Commands;
using ICSharpCode.ILSpy.Controls.TreeView;
using ICSharpCode.ILSpy.Docking;
using ICSharpCode.ILSpy.Search;
using ICSharpCode.ILSpy.ViewModels;
using ICSharpCode.ILSpy.Views;

namespace ICSharpCode.ILSpy.Mobile
{
	/// <summary>
	/// The main view on platforms that show a single view instead of windows. It works on the same
	/// <see cref="DockWorkspace"/> as the main window, but lays it out for a touch screen: on a phone
	/// either one tool pane or the active document fills the screen, on a wider screen they are side
	/// by side. The bar at the bottom switches between them. Dialogs open as overlays.
	/// </summary>
	public sealed class MobileShell : Panel, IDialogHost
	{
		// The narrowest view that leaves a readable width to a tool pane and a document together.
		const double SideBySideWidth = 720;
		// The desktop controls are dimensioned for a mouse; this brings tree rows and toolbar buttons
		// close to the size of a finger.
		const double TouchScale = 1.4;

		readonly MainWindowViewModel viewModel;
		readonly ILSpyDockFactory factory;
		readonly DockableViewRecycling recycling = new();
		readonly DockPanel chrome;
		readonly Grid body;
		readonly Border paneHost;
		readonly Border documentHost;
		readonly DockPanel documentArea;
		readonly ListBox documentTabs;
		readonly TextBlock emptyHint;
		readonly StackPanel pageBar;
		readonly ToggleButton documentButton;
		readonly Dictionary<ToolPaneModel, ToggleButton> paneButtons = new();
		readonly List<(Dialog Dialog, Control Overlay)> dialogs = new();
		readonly TaskCompletionSource initialized = new();

		ToolPaneModel activePane;
		bool showDocument;
		bool sideBySide;
		// Startup activates documents too (the About page, the restored selection). Only what the
		// user does may take them away from the assembly list.
		bool userInteracted;
		bool updatingTabs;
		TopLevel? attachedTo;

		public MobileShell(MainWindowViewModel viewModel, ToolPaneRegistry toolPanes)
		{
			ArgumentNullException.ThrowIfNull(viewModel);
			ArgumentNullException.ThrowIfNull(toolPanes);
			this.viewModel = viewModel;
			factory = (ILSpyDockFactory)viewModel.DockWorkspace.Factory;
			activePane = viewModel.AssemblyTreeModel;
			DataContext = viewModel;

			Bind(BackgroundProperty, this.GetResourceObservable("ILSpy.WindowBackground").ToBinding());
			Bind(TextElement.ForegroundProperty, this.GetResourceObservable("ILSpy.WindowForeground").ToBinding());
			AddTouchStyles();

			paneHost = new Border();
			paneHost.AddHandler(InputElement.TappedEvent, OnPaneTapped, RoutingStrategies.Bubble, handledEventsToo: true);
			paneHost.AddHandler(InputElement.DoubleTappedEvent, OnPaneDoubleTapped, RoutingStrategies.Bubble, handledEventsToo: true);
			emptyHint = new TextBlock {
				Text = "No assembly is open. Choose File, Open to pick a .dll, .exe or .nupkg file, "
					+ "or File, Open from NuGet feed to download a package.",
				TextWrapping = TextWrapping.Wrap,
				TextAlignment = TextAlignment.Center,
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center,
				Margin = new Thickness(24),
				MaxWidth = 320,
				FontSize = 16,
				IsHitTestVisible = false,
				IsVisible = false,
			};
			documentHost = new Border();
			documentTabs = CreateDocumentTabs();
			DockPanel.SetDock(documentTabs, Avalonia.Controls.Dock.Top);
			documentArea = new DockPanel { Children = { documentTabs, documentHost } };
			body = new Grid {
				Children = {
					new LayoutTransformControl {
						LayoutTransform = new ScaleTransform(TouchScale, TouchScale),
						Child = paneHost,
					},
					emptyHint,
					documentArea,
				},
			};

			documentButton = CreatePageButton("Code", () => ShowDocument());
			pageBar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
			foreach (var entry in toolPanes.Panes)
			{
				var pane = entry.Pane;
				var button = CreatePageButton(pane.Title, () => factory.ShowToolPane(pane.Id));
				paneButtons[pane] = button;
				pageBar.Children.Add(button);
			}
			pageBar.Children.Add(documentButton);

			chrome = new DockPanel();
			AddDocked(new NativeMenuBar(), Avalonia.Controls.Dock.Top);
			AddDocked(new ScrollViewer {
				HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
				VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
				Content = new LayoutTransformControl {
					LayoutTransform = new ScaleTransform(TouchScale, TouchScale),
					HorizontalAlignment = HorizontalAlignment.Left,
					Child = new MainToolBar(),
				},
			}, Avalonia.Controls.Dock.Top);
			AddDocked(new ContentControl {
				Content = viewModel.UpdatePanel,
				ContentTemplate = new FuncDataTemplate<UpdatePanelViewModel>((_, _) => new UpdatePanel()),
			}, Avalonia.Controls.Dock.Top);
			AddDocked(new ScrollViewer {
				HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
				VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
				Content = pageBar,
			}, Avalonia.Controls.Dock.Bottom);
			chrome.Children.Add(body);
			Children.Add(chrome);

			AddHandler(PointerPressedEvent, (_, _) => userInteracted = true, RoutingStrategies.Tunnel);
			factory.ToolPaneShown += OnToolPaneShown;
			factory.FocusedDockableChanged += OnFocusedDockableChanged;
			viewModel.DockWorkspace.PropertyChanged += OnWorkspacePropertyChanged;
			viewModel.DockWorkspace.TabPageMenuItems.CollectionChanged += OnTabsChanged;

			UpdateTabs();
			UpdatePages();
		}

		/// <summary>Completes when the assembly list has been loaded and files can be opened.</summary>
		public Task Started => initialized.Task;

		internal ToolPaneModel ActivePane => activePane;

		internal bool IsDocumentVisible => documentArea.IsVisible;

		internal bool IsPaneVisible => paneHost.IsEffectivelyVisible;

		void AddDocked(Control control, Avalonia.Controls.Dock dock)
		{
			DockPanel.SetDock(control, dock);
			chrome.Children.Add(control);
		}

		void AddTouchStyles()
		{
			Styles.Add(new Style(x => x.OfType<MenuItem>()) {
				Setters = {
					new Setter(MinHeightProperty, 40.0),
					new Setter(TemplatedControl.PaddingProperty, new Thickness(12, 8)),
				},
			});
			// The theme's own brush for a checked button is too dark for the text on it.
			Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("page").Class(":checked")
				.Template().OfType<ContentPresenter>()) {
				Setters = { new Setter(ContentPresenter.BackgroundProperty, new SolidColorBrush(Colors.Gray, 0.35)) },
			});
			AddDialogStyle(x => x.OfType<Button>());
			AddDialogStyle(x => x.OfType<TextBox>());
			AddDialogStyle(x => x.OfType<ComboBox>());
			AddDialogStyle(x => x.OfType<CheckBox>());
			AddDialogStyle(x => x.OfType<ListBoxItem>());

			void AddDialogStyle(Func<Selector, Selector> target)
			{
				Styles.Add(new Style(x => target(x.OfType<Border>().Class("dialog").Descendant())) {
					Setters = { new Setter(MinHeightProperty, 40.0) },
				});
			}
		}

		static ToggleButton CreatePageButton(string title, Action show)
		{
			var button = new ToggleButton {
				Classes = { "page" },
				Content = title,
				MinHeight = 48,
				MinWidth = 72,
				Padding = new Thickness(12, 4),
				HorizontalContentAlignment = HorizontalAlignment.Center,
				VerticalContentAlignment = VerticalAlignment.Center,
				Background = Brushes.Transparent,
				BorderThickness = new Thickness(0),
			};
			button.Click += (_, _) => show();
			return button;
		}

		ListBox CreateDocumentTabs()
		{
			var tabs = new ListBox {
				BorderThickness = new Thickness(0),
				ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Orientation = Orientation.Horizontal }),
				ItemTemplate = new FuncDataTemplate<ContentTabPage>((page, _) => {
					var title = new TextBlock {
						VerticalAlignment = VerticalAlignment.Center,
						MaxWidth = 180,
						TextTrimming = TextTrimming.CharacterEllipsis,
					};
					title.Bind(TextBlock.TextProperty, new Binding(nameof(ContentTabPage.Title)));
					var close = new Button {
						Content = "x",
						MinWidth = 36,
						MinHeight = 36,
						HorizontalContentAlignment = HorizontalAlignment.Center,
						VerticalContentAlignment = VerticalAlignment.Center,
						Background = Brushes.Transparent,
						BorderThickness = new Thickness(0),
						Command = page?.CloseCommand,
					};
					return new StackPanel {
						Orientation = Orientation.Horizontal,
						Spacing = 4,
						Children = { title, close },
					};
				}),
			};
			ScrollViewer.SetHorizontalScrollBarVisibility(tabs, ScrollBarVisibility.Hidden);
			ScrollViewer.SetVerticalScrollBarVisibility(tabs, ScrollBarVisibility.Disabled);
			tabs.SelectionChanged += (_, _) => {
				if (!updatingTabs && tabs.SelectedItem is ContentTabPage page)
					factory.SetActiveDockable(page);
			};
			return tabs;
		}

		void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateTabs();

		void UpdateTabs()
		{
			updatingTabs = true;
			try
			{
				var pages = factory.Documents?.VisibleDockables?.OfType<ContentTabPage>().ToArray() ?? [];
				documentTabs.ItemsSource = pages;
				documentTabs.SelectedItem = viewModel.DockWorkspace.ActiveContentTabPage;
				documentTabs.IsVisible = pages.Length > 1;
			}
			finally
			{
				updatingTabs = false;
			}
		}

		void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName != nameof(DockWorkspace.ActiveContentTabPage))
				return;
			UpdateTabs();
			if (userInteracted)
				ShowDocument();
			else
				UpdatePages();
		}

		void OnToolPaneShown(ToolPaneModel pane)
		{
			activePane = pane;
			showDocument = false;
			UpdatePages();
		}

		void OnFocusedDockableChanged(object? sender, Dock.Model.Core.Events.FocusedDockableChangedEventArgs e)
		{
			if (userInteracted && e.Dockable is ContentTabPage)
				ShowDocument();
		}

		internal void ShowDocument()
		{
			showDocument = true;
			UpdatePages();
		}

		void UpdatePages()
		{
			bool paneVisible = sideBySide || !showDocument;
			bool documentVisible = sideBySide || showDocument;

			SetContent(paneHost, activePane);
			SetContent(documentHost, viewModel.DockWorkspace.ActiveContentTabPage);
			body.Children[0].IsVisible = paneVisible;
			documentArea.IsVisible = documentVisible;
			UpdateEmptyHint();

			body.ColumnDefinitions = new ColumnDefinitions(sideBySide ? "2*,3*" : "*");
			Grid.SetColumn(documentArea, sideBySide ? 1 : 0);

			foreach (var (pane, button) in paneButtons)
				button.IsChecked = paneVisible && ReferenceEquals(pane, activePane);
			documentButton.IsVisible = !sideBySide;
			documentButton.IsChecked = documentVisible;
		}

		void UpdateEmptyHint()
			=> emptyHint.IsVisible = (sideBySide || !showDocument)
				&& activePane is AssemblyTreeModel tree
				&& initialized.Task.IsCompleted
				&& tree.AssemblyList is not { Count: > 0 };

		void SetContent(Border host, Dock.Model.Core.IDockable? dockable)
		{
			if (dockable == null)
			{
				host.Child = null;
				return;
			}
			if (recycling.Build(dockable, host.Child, null) is not Control view)
				return;
			view.DataContext = dockable;
			if (!ReferenceEquals(host.Child, view))
				host.Child = view;
		}

		void OnPaneTapped(object? sender, TappedEventArgs e)
		{
			if (sideBySide || e.Source is not Visual source
				|| source.FindAncestorOfType<ToggleButton>(includeSelf: true) != null)
			{
				return;
			}
			// A tap on the icon of an assembly-tree row expands it; see SharpTreeView.
			bool opens = activePane switch {
				AssemblyTreeModel => !e.Handled && source.FindAncestorOfType<SharpTreeViewItem>(includeSelf: true) != null,
				SearchPaneModel => source.FindAncestorOfType<DataGridRow>(includeSelf: true) != null,
				_ => false,
			};
			if (opens)
				ShowDocument();
		}

		void OnPaneDoubleTapped(object? sender, TappedEventArgs e)
		{
			if (sideBySide || activePane is AssemblyTreeModel || e.Source is not Visual source)
				return;
			if (source.FindAncestorOfType<SharpTreeViewItem>(includeSelf: true) != null
				|| source.FindAncestorOfType<DataGridRow>(includeSelf: true) != null)
			{
				ShowDocument();
			}
		}

		protected override void OnSizeChanged(SizeChangedEventArgs e)
		{
			base.OnSizeChanged(e);
			bool wide = e.NewSize.Width >= SideBySideWidth;
			if (wide == sideBySide)
				return;
			sideBySide = wide;
			UpdatePages();
		}

		protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
		{
			base.OnAttachedToVisualTree(e);
			attachedTo = TopLevel.GetTopLevel(this);
			if (attachedTo == null)
				return;
			UiContext.SetSingleView(attachedTo, this);
			attachedTo.BackRequested += OnBackRequested;
			if (attachedTo.InsetsManager is { } insets)
				insets.SafeAreaChanged += OnSafeAreaChanged;
			if (attachedTo.InputPane is { } inputPane)
				inputPane.StateChanged += OnInputPaneChanged;
			UpdateMargins();
			// Attaching the menu adds a child to this panel, which is not possible from in here.
			Dispatcher.UIThread.Post(() => {
				if (attachedTo == null)
					return;
				MainMenu.Attach(attachedTo);
				Initialize();
			});
		}

		protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
		{
			base.OnDetachedFromVisualTree(e);
			if (attachedTo == null)
				return;
			attachedTo.BackRequested -= OnBackRequested;
			if (attachedTo.InsetsManager is { } insets)
				insets.SafeAreaChanged -= OnSafeAreaChanged;
			if (attachedTo.InputPane is { } inputPane)
				inputPane.StateChanged -= OnInputPaneChanged;
			UiContext.ClearSingleView(attachedTo);
			attachedTo = null;
		}

		void Initialize()
		{
			if (initialized.Task.IsCompleted)
				return;
			viewModel.AssemblyTreeModel.Initialize();
			initialized.SetResult();
			if (viewModel.AssemblyTreeModel.Root is { } root)
				root.Children.CollectionChanged += (_, _) => UpdateEmptyHint();
			viewModel.AssemblyTreeModel.PropertyChanged += (_, e) => {
				if (e.PropertyName == nameof(AssemblyTreeModel.Root))
				{
					if (viewModel.AssemblyTreeModel.Root is { } newRoot)
						newRoot.Children.CollectionChanged += (_, _) => UpdateEmptyHint();
					UpdateEmptyHint();
				}
			};
			UpdateEmptyHint();
			// Later than the menu and toolbar, which report what they could not create.
			Dispatcher.UIThread.Post(() => MainWindow.SurfaceCompositionErrors(activate: false), DispatcherPriority.Background);
		}

		/// <summary>
		/// Takes the view out of the activity that showed it, so that a new one can show it.
		/// </summary>
		public void DetachFromParent()
		{
			if (Parent is ContentControl parent)
				parent.Content = null;
		}

		void OnSafeAreaChanged(object? sender, SafeAreaChangedArgs e) => UpdateMargins();

		void OnInputPaneChanged(object? sender, InputPaneStateEventArgs e) => UpdateMargins();

		// Keeps the interface clear of the system bars and of the on-screen keyboard. The background
		// still covers the whole view.
		void UpdateMargins()
		{
			var margin = attachedTo?.InsetsManager?.SafeAreaPadding ?? default;
			if (attachedTo?.InputPane is { State: InputPaneState.Open } inputPane)
			{
				// The keyboard covers the system bar at the bottom as well.
				margin = new Thickness(margin.Left, margin.Top, margin.Right,
					Math.Max(margin.Bottom, inputPane.OccludedRect.Height));
			}
			chrome.Margin = margin;
			foreach (var (_, overlay) in dialogs)
				((Border)overlay).Padding = OverlayPadding(margin);
		}

		static Thickness OverlayPadding(Thickness margin) => margin + new Thickness(12);

		void OnBackRequested(object? sender, RoutedEventArgs e)
		{
			if (dialogs.Count > 0)
			{
				dialogs[^1].Dialog.Close();
				e.Handled = true;
			}
			else if (showDocument && !sideBySide)
			{
				showDocument = false;
				UpdatePages();
				e.Handled = true;
			}
		}

		void IDialogHost.OpenDialog(Dialog dialog)
		{
			var title = new TextBlock {
				Text = dialog.Title,
				FontSize = 16,
				FontWeight = FontWeight.Bold,
				TextWrapping = TextWrapping.Wrap,
				Margin = new Thickness(12, 12, 12, 0),
			};
			DockPanel.SetDock(title, Avalonia.Controls.Dock.Top);
			var frame = new Border {
				Classes = { "dialog" },
				BorderBrush = Brushes.Gray,
				BorderThickness = new Thickness(1),
				Child = new DockPanel { Children = { title, CreateDialogScroller(dialog) } },
			};
			frame.Bind(Border.BackgroundProperty, this.GetResourceObservable("ILSpy.WindowBackground").ToBinding());
			if (!double.IsNaN(dialog.DialogWidth))
				frame.MaxWidth = dialog.DialogWidth;
			if (dialog.SizeToContent == SizeToContent.Manual)
			{
				if (!double.IsNaN(dialog.DialogHeight))
					frame.MaxHeight = dialog.DialogHeight;
			}
			else
			{
				frame.VerticalAlignment = VerticalAlignment.Center;
				if (dialog.SizeToContent == SizeToContent.WidthAndHeight)
					frame.HorizontalAlignment = HorizontalAlignment.Center;
			}
			var overlay = new Border {
				Background = new SolidColorBrush(Colors.Black, 0.5),
				Padding = OverlayPadding(chrome.Margin),
				Child = frame,
			};
			dialogs.Add((dialog, overlay));
			Children.Add(overlay);
			Dispatcher.UIThread.Post(dialog.RaiseOpened, DispatcherPriority.Loaded);
		}

		// A dialog that is wider than the screen keeps the width its layout needs and scrolls.
		static ScrollViewer CreateDialogScroller(Dialog dialog)
		{
			var scroller = new ScrollViewer {
				HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
				VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
				Content = dialog,
			};
			if (dialog.SizeToContent == SizeToContent.WidthAndHeight)
				scroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
			else
				scroller.SizeChanged += (_, e) => dialog.Width = Math.Max(e.NewSize.Width, dialog.DialogMinWidth);
			return scroller;
		}

		void IDialogHost.CloseDialog(Dialog dialog)
		{
			int index = dialogs.FindIndex(d => ReferenceEquals(d.Dialog, dialog));
			if (index < 0)
				return;
			Children.Remove(dialogs[index].Overlay);
			dialogs.RemoveAt(index);
		}
	}
}

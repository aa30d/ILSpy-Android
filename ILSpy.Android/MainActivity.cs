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


using Android.App;
using Android.Content;
using Android.Content.PM;

using Avalonia.Android;

namespace ICSharpCode.ILSpy.Android
{
	// SingleTask: a file opened from another app is delivered to the running instance instead of
	// starting a second one, which could not share the single main view.
	// The listed configuration changes are handled by Avalonia's layout, so they must not
	// recreate the activity.
	[Activity(
		Label = "ILSpy",
		Theme = "@style/ILSpyTheme",
		Icon = "@mipmap/ilspy",
		MainLauncher = true,
		Exported = true,
		LaunchMode = LaunchMode.SingleTask,
		ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout
			| ConfigChanges.SmallestScreenSize | ConfigChanges.UiMode | ConfigChanges.Density
			| ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden)]
	// Lets file managers and mail clients open an assembly with ILSpy. They know .dll and .exe files
	// by different types, or only as binary data.
	[IntentFilter(
		new[] { Intent.ActionView },
		Categories = new[] { Intent.CategoryDefault },
		DataSchemes = new[] { "content" },
		DataMimeTypes = new[] {
			"application/x-msdownload",
			"application/x-msdos-program",
			"application/vnd.microsoft.portable-executable",
			"application/octet-stream",
		})]
	public class MainActivity : AvaloniaMainActivity
	{
	}
}

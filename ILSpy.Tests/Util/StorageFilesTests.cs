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
using System.IO;
using System.Reflection;
using System.Threading.Tasks;

using Avalonia.Platform.Storage;

using AwesomeAssertions;

using ICSharpCode.ILSpy.Util;

using NUnit.Framework;

namespace ICSharpCode.ILSpy.Tests.Util;

/// <summary>
/// Android's pickers return items that are known by a content URI and have no path. Opening one
/// has to produce a readable copy, and exporting to one has to deliver what was written to the
/// stand-in path.
/// </summary>
[TestFixture]
public class StorageFilesTests
{
	string directory = null!;

	[SetUp]
	public void CreateDirectory()
		=> directory = Directory.CreateTempSubdirectory("ILSpy.StorageFiles").FullName;

	[TearDown]
	public void DeleteDirectory() => Directory.Delete(directory, recursive: true);

	[Test]
	public async Task Opening_A_Pathless_File_Yields_A_Copy_Under_Its_Own_Name()
	{
		var file = ContentItem.File("Library.dll", [1, 2, 3]);

		var path = await StorageFiles.GetReadablePathAsync(file, directory);

		Path.GetFileName(path).Should().Be("Library.dll");
		File.ReadAllBytes(path).Should().Equal(1, 2, 3);
	}

	[Test]
	public async Task Opening_The_Same_File_Again_Updates_The_Copy_In_Place()
	{
		var first = await StorageFiles.GetReadablePathAsync(ContentItem.File("Library.dll", [1]), directory);
		var second = await StorageFiles.GetReadablePathAsync(ContentItem.File("Library.dll", [2]), directory);

		second.Should().Be(first, "a saved assembly list refers to the copy by its path");
		File.ReadAllBytes(second).Should().Equal(2);
	}

	[Test]
	public async Task Files_Of_The_Same_Name_From_Different_Places_Do_Not_Replace_Each_Other()
	{
		var first = await StorageFiles.GetReadablePathAsync(ContentItem.File("Library.dll", [1], "a"), directory);
		var second = await StorageFiles.GetReadablePathAsync(ContentItem.File("Library.dll", [2], "b"), directory);

		second.Should().NotBe(first);
		File.ReadAllBytes(first).Should().Equal(1);
	}

	[Test]
	public async Task A_File_Name_Cannot_Leave_The_Import_Directory()
	{
		var path = await StorageFiles.GetReadablePathAsync(ContentItem.File("../../escaped.dll", [1]), directory);

		Path.GetFullPath(path).Should().StartWith(directory + Path.DirectorySeparatorChar);
	}

	[Test]
	public async Task Completing_A_File_Export_Delivers_The_Content_And_Removes_The_Stand_In()
	{
		var file = ContentItem.File("Code.cs", []);
		var path = StorageFiles.GetWritablePath(file, directory);
		File.WriteAllBytes(path, [4, 5]);

		await StorageFiles.CompleteExportAsync(path);

		ContentItem.Of(file).Content.Should().Equal(4, 5);
		Directory.GetFileSystemEntries(directory).Should().BeEmpty();
	}

	[Test]
	public async Task Completing_A_Folder_Export_Recreates_The_Whole_Tree()
	{
		var folder = ContentItem.Folder("Output");
		var path = StorageFiles.GetWritablePath(folder, directory);
		File.WriteAllBytes(Path.Combine(path, "Project.csproj"), [1]);
		Directory.CreateDirectory(Path.Combine(path, "Properties"));
		File.WriteAllBytes(Path.Combine(path, "Properties", "AssemblyInfo.cs"), [2]);

		await StorageFiles.CompleteExportAsync(path);

		var children = ContentItem.Of(folder).Children;
		children["Project.csproj"].Content.Should().Equal(1);
		children["Properties"].Children["AssemblyInfo.cs"].Content.Should().Equal(2);
	}

	[Test]
	public async Task Completing_An_Ordinary_Path_Leaves_The_File_Alone()
	{
		var path = Path.Combine(directory, "Code.cs");
		File.WriteAllBytes(path, [1]);

		await StorageFiles.CompleteExportAsync(path);

		File.Exists(path).Should().BeTrue("on the desktop the picked path is the file itself");
	}

	// The storage interfaces cannot be implemented in source, only at run time.
	public class ContentItem : DispatchProxy
	{
		string name = "";
		string uri = "";

		public byte[] Content { get; private set; } = [];

		public Dictionary<string, ContentItem> Children { get; } = new();

		public static IStorageFile File(string name, byte[] content, string place = "a")
		{
			var file = Create<IStorageFile, ContentItem>();
			var item = Of(file);
			(item.name, item.uri, item.Content) = (name, "content://" + place + "/1", content);
			return file;
		}

		public static IStorageFolder Folder(string name)
		{
			var folder = Create<IStorageFolder, ContentItem>();
			var item = Of(folder);
			(item.name, item.uri) = (name, "content://tree/1");
			return folder;
		}

		public static ContentItem Of(IStorageItem item) => (ContentItem)(object)item;

		protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
		{
			switch (targetMethod?.Name)
			{
				case "get_Name":
					return name;
				case "get_Path":
					return new Uri(uri);
				case nameof(IStorageFile.OpenReadAsync):
					return Task.FromResult<Stream>(new MemoryStream(Content));
				case nameof(IStorageFile.OpenWriteAsync):
					return Task.FromResult<Stream>(new WriteStream(this));
				case nameof(IStorageFolder.CreateFileAsync):
					var file = File((string)args![0]!, []);
					Children.Add((string)args[0]!, Of(file));
					return Task.FromResult<IStorageFile?>(file);
				case nameof(IStorageFolder.CreateFolderAsync):
					var folder = Folder((string)args![0]!);
					Children.Add((string)args[0]!, Of(folder));
					return Task.FromResult<IStorageFolder?>(folder);
				default:
					throw new NotSupportedException(targetMethod?.Name);
			}
		}

		sealed class WriteStream(ContentItem item) : MemoryStream
		{
			protected override void Dispose(bool disposing)
			{
				item.Content = ToArray();
				base.Dispose(disposing);
			}
		}
	}
}

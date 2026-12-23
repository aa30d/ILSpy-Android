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
using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

using Avalonia.Platform.Storage;

namespace ICSharpCode.ILSpy.Util
{
	/// <summary>
	/// Bridges files that have no path of their own to code that works on paths. Android hands out
	/// picked files as content URIs: one that is opened is copied into the application's storage, and
	/// one that is written to gets a path there which <see cref="CompleteExportAsync"/> copies out
	/// once the file is complete. Files that do have a path are used in place.
	/// </summary>
	public static class StorageFiles
	{
		static readonly ConcurrentDictionary<string, IStorageItem> pendingExports = new(StringComparer.Ordinal);

		static string GetDirectory(string name)
			=> Path.Combine(
				Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
				"ICSharpCode", "ILSpy", name);

		/// <summary>Returns a path from which <paramref name="file"/> can be read.</summary>
		public static Task<string> GetReadablePathAsync(IStorageFile file)
			=> GetReadablePathAsync(file, GetDirectory("Imported"));

		internal static async Task<string> GetReadablePathAsync(IStorageFile file, string importDirectory)
		{
			ArgumentNullException.ThrowIfNull(file);
			if (file.TryGetLocalPath() is { Length: > 0 } path)
				return path;

			// One directory per source: files of the same name from different places must not replace
			// each other, and picking a file again must update the copy an assembly list refers to.
			var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(file.Path.ToString())));
			var directory = Path.Combine(importDirectory, hash[..16]);
			Directory.CreateDirectory(directory);
			path = Path.Combine(directory, SafeFileName(file.Name));

			// A loaded assembly may still be mapped, so the old copy is replaced rather than rewritten.
			var temporary = path + ".tmp";
			using (var source = await file.OpenReadAsync().ConfigureAwait(false))
			using (var target = File.Create(temporary))
				await source.CopyToAsync(target).ConfigureAwait(false);
			File.Move(temporary, path, overwrite: true);
			return path;
		}

		/// <summary>
		/// Returns a path to which the contents of <paramref name="target"/> (a file or a folder) can
		/// be written. The writer has to call <see cref="CompleteExportAsync"/> when it is done.
		/// </summary>
		public static string GetWritablePath(IStorageItem target)
			=> GetWritablePath(target, GetDirectory("Exports"));

		internal static string GetWritablePath(IStorageItem target, string exportDirectory)
		{
			ArgumentNullException.ThrowIfNull(target);
			if (target.TryGetLocalPath() is { Length: > 0 } path)
				return path;

			var directory = Path.Combine(exportDirectory, Guid.NewGuid().ToString("N"));
			path = Path.Combine(directory, SafeFileName(target.Name));
			Directory.CreateDirectory(target is IStorageFolder ? path : directory);
			pendingExports[path] = target;
			return path;
		}

		/// <summary>
		/// Removes what exports that failed or were cancelled in an earlier run left behind. Must not
		/// run once an export may have started.
		/// </summary>
		public static void DeleteAbandonedExports()
		{
			try
			{
				var directory = GetDirectory("Exports");
				if (Directory.Exists(directory))
					Directory.Delete(directory, recursive: true);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				// It is tried again in the next run.
			}
		}

		/// <summary>
		/// Copies what was written to <paramref name="path"/> to the place the user picked, if the
		/// path only stands in for it, and removes the stand-in. Does nothing for any other path.
		/// </summary>
		public static async Task CompleteExportAsync(string path)
		{
			ArgumentNullException.ThrowIfNull(path);
			if (!pendingExports.TryRemove(path, out var target))
				return;
			switch (target)
			{
				case IStorageFolder folder:
					await CopyDirectoryAsync(path, folder).ConfigureAwait(false);
					break;
				case IStorageFile file:
					await CopyFileAsync(path, file).ConfigureAwait(false);
					break;
			}
			// The parent directory was created for this export alone.
			Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
		}

		static async Task CopyDirectoryAsync(string source, IStorageFolder target)
		{
			foreach (var file in Directory.EnumerateFiles(source))
			{
				var created = await target.CreateFileAsync(Path.GetFileName(file)).ConfigureAwait(false)
					?? throw new IOException($"Could not create '{Path.GetFileName(file)}' in '{target.Name}'.");
				await CopyFileAsync(file, created).ConfigureAwait(false);
			}
			foreach (var directory in Directory.EnumerateDirectories(source))
			{
				var created = await target.CreateFolderAsync(Path.GetFileName(directory)).ConfigureAwait(false)
					?? throw new IOException($"Could not create '{Path.GetFileName(directory)}' in '{target.Name}'.");
				await CopyDirectoryAsync(directory, created).ConfigureAwait(false);
			}
		}

		static async Task CopyFileAsync(string source, IStorageFile target)
		{
			using var input = File.OpenRead(source);
			using var output = await target.OpenWriteAsync().ConfigureAwait(false);
			await input.CopyToAsync(output).ConfigureAwait(false);
		}

		// The name comes from another application and must stay inside the directory it is put in.
		static string SafeFileName(string name)
		{
			var fileName = Path.GetFileName(name.Replace('\\', '/'));
			return fileName is "" or "." or ".." ? "file" : fileName;
		}
	}
}

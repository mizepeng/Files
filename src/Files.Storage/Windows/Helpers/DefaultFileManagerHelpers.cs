// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.Win32;

namespace Files.Storage;

/// <summary>
/// 本 fork 维护：判断 Files 是否已被设为默认文件管理器。
/// 设置页（AdvancedViewModel）与 Files.App.Server 的 Win+E 钩子共用这一判定，两边结论保持一致。
/// </summary>
public static class DefaultFileManagerHelpers
{
	/// <summary>
	/// 判定读取的注册表键，相对于 HKEY_CLASSES_ROOT。
	/// SetFilesAsDefault.reg 写的是 HKCU\SOFTWARE\Classes 下的同名键。
	/// </summary>
	public const string FolderOpenCommandKey = @"Folder\shell\open\command";

	/// <summary>
	/// 设置页切换「设为默认文件管理器」后置位的命名事件（自动重置），
	/// Files.App.Server 的 Win+E 钩子线程等待它，收到后立即重新判定、装上或卸下钩子。
	/// </summary>
	public const string ChangedEventName = @"Local\Files.App.Server.WinEHook.DefaultFileManagerChanged";

	/// <summary>
	/// 文件夹的「打开」命令指向 Files.App.Launcher.exe 时，视为已设为默认文件管理器。
	/// </summary>
	public static bool IsSetAsDefaultFileManager()
	{
		using var subkey = Registry.ClassesRoot.OpenSubKey(FolderOpenCommandKey);
		var command = (string?)subkey?.GetValue(string.Empty);

		return !string.IsNullOrEmpty(command) && command.Contains("Files.App.Launcher.exe");
	}
}

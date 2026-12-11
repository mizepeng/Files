// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using System.Runtime.CompilerServices;
using Windows.System;

namespace Files.App.Utils
{
	/// <summary>
	/// 导航诊断日志（4.3.5.2 诊断构建），用于排查「返回上一级偶尔一次退两级」。
	/// 所有日志以 [NavDiag] 开头写入应用日志 debug_unprivileged.log，只记录、不改变任何行为。
	/// 排查结束后删除本文件，并删除全部 NavDiag 调用（搜索 "NavDiag"）即可整体移除。
	/// </summary>
	internal static class NavDiag
	{
		private const string Prefix = "[NavDiag]";

		/// <summary>
		/// 回退/前进栈只输出最后几条（最新的在最右）。
		/// </summary>
		private const int StackTailCount = 5;

		/// <summary>
		/// 调用来源只保留应用自身的前几帧。
		/// </summary>
		private const int CallerFrameCount = 10;

		private static long _sequence;

		private static int _nextObjectId;

		private static readonly ConditionalWeakTable<object, string> _objectIds = new();

		private static readonly ConditionalWeakTable<Frame, StrongBox<string>> _frameCurrentPaths = new();

		public static void Log(string message)
		{
			var sequence = Interlocked.Increment(ref _sequence);
			App.Logger.LogInformation($"{Prefix} #{sequence} [T{Environment.CurrentManagedThreadId}] {message}");
		}

		/// <summary>
		/// 给对象分配一个稳定的短标识（类型名#序号），用来区分不同标签页、窗格、列里的 ShellPage。
		/// </summary>
		public static string Id(object? obj)
		{
			if (obj is null)
				return "<null>";

			return _objectIds.GetValue(obj, o => $"{o.GetType().Name}#{Interlocked.Increment(ref _nextObjectId)}");
		}

		/// <summary>
		/// 应用日志会把 "C:\..." 形式的路径脱敏成 %Private%，诊断需要看清是哪一级目录，
		/// 所以改用正斜杠输出以保留目录名（用户名片段仍会被日志脱敏）。
		/// </summary>
		public static string PathText(string? path)
		{
			if (path is null)
				return "<null>";
			if (path.Length == 0)
				return "<empty>";

			return path.Replace('\\', '/');
		}

		public static string Page(Type? pageType)
		{
			if (pageType is null)
				return "<null>";

			var name = pageType.Name;
			if (name.EndsWith("LayoutPage", StringComparison.Ordinal))
				return name[..^"LayoutPage".Length];
			if (name.EndsWith("Page", StringComparison.Ordinal))
				return name[..^"Page".Length];

			return name;
		}

		public static string Param(object? parameter)
		{
			return parameter switch
			{
				null => "<null>",
				NavigationArguments { IsSearchResultPage: true } args => $"search[{PathText(args.SearchPathParam)}]",
				NavigationArguments args => PathText(args.NavPathParam),
				string text => PathText(text),
				_ => $"<{parameter.GetType().Name}>"
			};
		}

		public static bool IsLayoutSwitch(object? parameter)
		{
			return parameter is NavigationArguments { IsLayoutSwitch: true };
		}

		public static string Entry(PageStackEntry? entry)
		{
			if (entry is null)
				return "<null>";

			var layoutSwitch = IsLayoutSwitch(entry.Parameter) ? "(LS)" : string.Empty;
			return $"{Page(entry.SourcePageType)}:{Param(entry.Parameter)}{layoutSwitch}";
		}

		public static string Stack(IList<PageStackEntry> stack)
		{
			var tail = stack.Skip(Math.Max(0, stack.Count - StackTailCount)).Select(Entry);
			var ellipsis = stack.Count > StackTailCount ? "…, " : string.Empty;
			return $"[{stack.Count}] {ellipsis}{string.Join(", ", tail)}";
		}

		public static string FrameState(Frame frame)
		{
			var currentPath = _frameCurrentPaths.TryGetValue(frame, out var box) ? box.Value : "<未知>";
			return $"back={Stack(frame.BackStack)} | cur={Page(frame.CurrentSourcePageType)}:{currentPath} | fwd={Stack(frame.ForwardStack)}";
		}

		public static string ShellText(IShellPage? shell)
		{
			if (shell is null)
				return "<null>";

			var isCurrent = shell is BaseShellPage baseShell ? baseShell.IsCurrentInstance.ToString() : "?";
			return $"{Id(shell)}(current={isCurrent}, wd={PathText(shell.ShellViewModel?.WorkingDirectory)})";
		}

		/// <summary>
		/// 返回调用方的应用内调用链（最近的在最左），用来判断是哪个入口触发了导航。
		/// 经 DispatcherQueue 排队后的调用只能看到排队之后的帧，需结合 HotKey 日志看；热键里的导航命令现为直接执行，调用链可见 MainPage 按键处理。
		/// </summary>
		public static string Caller()
		{
			var frames = new List<string>();
			foreach (var rawLine in new StackTrace(1, false).ToString().Split('\n'))
			{
				var line = rawLine.Trim();
				if (!line.StartsWith("at ", StringComparison.Ordinal))
					continue;

				line = line[3..];
				var parenIndex = line.IndexOf('(');
				if (parenIndex > 0)
					line = line[..parenIndex];

				// 只保留应用自身的帧，系统与 WinRT 帧对判断来源没有帮助
				if (!line.StartsWith("Files.App.", StringComparison.Ordinal) ||
					line.StartsWith("Files.App.Utils.NavDiag", StringComparison.Ordinal))
					continue;

				frames.Add(line["Files.App.".Length..]);
				if (frames.Count == CallerFrameCount)
					break;
			}

			return frames.Count == 0 ? "<无应用帧>" : string.Join(" < ", frames);
		}

		/// <summary>
		/// 订阅 ShellPage 内容 Frame 的导航事件，记录每次 Navigating / Navigated / NavigationStopped 前后的栈。
		/// </summary>
		public static void AttachFrame(BaseShellPage shell, Frame frame)
		{
			frame.Navigating += (s, e) =>
			{
				Log($"Frame.Navigating shell={ShellText(shell)} mode={e.NavigationMode} to={Page(e.SourcePageType)}:{Param(e.Parameter)} isLayoutSwitch={IsLayoutSwitch(e.Parameter)} | before: {FrameState(frame)}");
			};

			frame.Navigated += (s, e) =>
			{
				_frameCurrentPaths.AddOrUpdate(frame, new StrongBox<string>(Param(e.Parameter)));
				Log($"Frame.Navigated shell={ShellText(shell)} mode={e.NavigationMode} page={Page(e.SourcePageType)}:{Param(e.Parameter)} isLayoutSwitch={IsLayoutSwitch(e.Parameter)} | after: {FrameState(frame)}");
			};

			frame.NavigationStopped += (s, e) =>
			{
				Log($"Frame.NavigationStopped shell={ShellText(shell)} mode={e.NavigationMode} page={Page(e.SourcePageType)}:{Param(e.Parameter)} | {FrameState(frame)}");
			};
		}

		/// <summary>
		/// 记录 ShellPage 收到的鼠标侧键按下（只记侧键，普通点击不记）。
		/// </summary>
		public static void PointerPressed(BaseShellPage shell, PointerRoutedEventArgs args)
		{
			var point = args.GetCurrentPoint(shell);
			var properties = point.Properties;
			if (!properties.IsXButton1Pressed && !properties.IsXButton2Pressed)
				return;

			var originalSource = args.OriginalSource?.GetType().Name ?? "<null>";
			Log($"PointerPressed shell={ShellText(shell)} xButton1={properties.IsXButton1Pressed} xButton2={properties.IsXButton2Pressed} updateKind={properties.PointerUpdateKind} device={args.Pointer.PointerDeviceType} pointerId={args.Pointer.PointerId} timestamp={point.Timestamp} handled={args.Handled} originalSource={originalSource}");
		}

		private static bool IsNavigationCommand(CommandCodes code)
		{
			return code is CommandCodes.NavigateBack or CommandCodes.NavigateForward or CommandCodes.NavigateUp;
		}

		private static bool IsNavigationKey(VirtualKey key)
		{
			return key is VirtualKey.XButton1 or VirtualKey.XButton2 or VirtualKey.GoBack or VirtualKey.GoForward;
		}

		/// <summary>
		/// 记录 MainPage 热键处理中与导航有关的按键（含鼠标侧键 XButton1/XButton2 产生的键事件）。
		/// </summary>
		public static void HotKeyDown(VirtualKey key, KeyModifiers modifiers, CommandCodes code, bool keyReleased, bool isInTextBox, bool isRepeat)
		{
			if (!IsNavigationCommand(code) && !IsNavigationKey(key))
				return;

			Log($"HotKey.Down key={key} modifiers={modifiers} command={code} keyReleased={keyReleased} inTextBox={isInTextBox} repeat={isRepeat}");
		}

		/// <summary>
		/// 记录热键分派。上游 #19311 起只有 OpenItem 经 DispatcherQueue 排队，其余命令（含导航）在按键处理中直接执行。
		/// </summary>
		public static void HotKeyDispatch(CommandCodes code, bool isExecutable, bool queued)
		{
			if (!IsNavigationCommand(code))
				return;

			Log($"HotKey.Dispatch {(queued ? "排队执行" : "直接执行")} command={code} isExecutable={isExecutable}");
		}

		public static void HotKeyUp(VirtualKey key)
		{
			if (!IsNavigationKey(key) && key is not VirtualKey.Back and not VirtualKey.Left and not VirtualKey.Up)
				return;

			Log($"HotKey.Up key={key}（keyReleased 置为 true）");
		}
	}
}

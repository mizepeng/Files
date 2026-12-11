// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.System;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Files.App.Server;

/// <summary>
/// 本 fork 维护（同步上游时保留）：Win+E 全局低级键盘钩子。
/// <para>
/// Windows 11 26300 起 explorer 在进程内直接处理 Win+E，不再读取
/// HKCU\Software\Classes\CLSID\{52205fd8-5dfb-447d-801a-d0b52f2e83e1}\shell\opennewwindow，
/// 「设为默认文件管理器」后 Win+E 仍会打开资源管理器。
/// 这里在 Files 运行期间（含后台运行）用 WH_KEYBOARD_LL 钩子接管 Win+E，
/// 改为通过 files-dev: 协议激活 Files，与 Files.App.Launcher.exe 无参调用、托盘图标单击走同一条激活路径。
/// </para>
/// <para>
/// 钩子装在 Files.App.Server：Files.App 是一个窗口一个进程，关窗即退出；
/// Server 是包内单实例的进程，后台运行和托盘图标都在这里，只要 Files 在运行它就在。
/// 管理员权限的 Server 不装钩子，另用命名互斥体保证同一登录会话里只有一个进程持有钩子。
/// </para>
/// <para>
/// 只在「已设为默认文件管理器」时启用（与设置页共用 <see cref="DefaultFileManagerHelpers.IsSetAsDefaultFileManager"/>），
/// 设置页切换后置位命名事件 <see cref="DefaultFileManagerHelpers.ChangedEventName"/> 通知这里，钩子线程收到后立即装上或卸下钩子；
/// 不经过设置页的改动（如手动导入 .reg）要等 Server 重启后才生效：打包的 Server 进程收不到注册表变化通知（4.4.0.4 实测），所以不监视注册表。
/// </para>
/// <para>
/// 已知限制：前台是管理员权限的窗口时，UIPI 不会把按键交给普通权限进程的低级钩子，此时 Win+E 照常打开资源管理器；
/// Files 没有运行（Server 进程已退出）时同样拦截不到。
/// </para>
/// </summary>
internal static partial class WinEHook
{
	// 同一登录会话内只允许一个进程持有钩子
	private const string MutexName = @"Local\Files.App.Server.WinEHook";

	// 注入占位键时写进 dwExtraInfo 的标记，钩子见到它直接放行
	private const nuint InjectedKeyMarker = 0x46494C45;

	// 占位键：0xE8 是未分配的虚拟键，按下、抬起都不会产生任何效果
	private const VIRTUAL_KEY DummyKey = (VIRTUAL_KEY)0xE8;

	// 与 Launcher 无参调用、托盘图标单击相同的协议激活
	private static readonly Uri ActivationUri = new("files-dev:");

	private static readonly DispatcherQueueHandler OpenWindowHandler = OpenFilesWindow;

	private static Thread? hookThread;
	private static ManualResetEvent? stopEvent;
	private static DispatcherQueue? dispatcherQueue;

	// 注入占位键失败时的错误码：钩子线程写入，调度线程读出后清零
	private static int injectError;

	// 以下两个字段只在钩子线程上读写
	private static HHOOK hook;
	private static bool isSuppressingE;

	/// <summary>
	/// 启动钩子线程。
	/// 钩子线程按「是否已设为默认文件管理器」实时装上或卸下钩子，直到 <see cref="Stop"/>。
	/// </summary>
	/// <param name="queue">
	/// Server 的调度队列，打开窗口的动作投递到这里执行（与托盘图标单击同一线程）。
	/// </param>
	internal static void Start(DispatcherQueue queue)
	{
		// 管理员权限的 Server 只服务以管理员身份运行的 Files，Win+E 由普通权限的 Server 负责
		if (Environment.IsPrivilegedProcess)
		{
			Program.Logger.LogInformation("[WinEHook] 当前 Server 进程以管理员权限运行，不安装 Win+E 钩子");
			return;
		}

		dispatcherQueue = queue;
		var stop = new ManualResetEvent(false);
		stopEvent = stop;
		hookThread = new Thread(() => Run(stop))
		{
			IsBackground = true,
			Name = "WinEHook",
		};
		hookThread.Start();
	}

	/// <summary>
	/// 停止钩子线程：卸下钩子、释放互斥体。
	/// Server 退出时调用；进程被直接结束时，系统也会自动移除钩子、释放互斥体。
	/// </summary>
	internal static void Stop()
	{
		if (hookThread is null || stopEvent is null)
			return;

		stopEvent.Set();

		// 线程没退出时不释放停止事件，它可能还在等待这个句柄
		if (hookThread.Join(TimeSpan.FromSeconds(2)))
			stopEvent.Dispose();
		else
			Program.Logger.LogWarning("[WinEHook] 钩子线程未在 2 秒内退出");

		hookThread = null;
		stopEvent = null;
	}

	/// <summary>
	/// 钩子线程主体。
	/// 低级钩子的回调由安装它的线程的消息循环派发，所以钩子的安装、卸载和消息循环都在这个专用线程上；
	/// 同一个循环里等待设置页的通知、互斥体（接管）和停止信号。
	/// </summary>
	private static void Run(ManualResetEvent stop)
	{
		Mutex? mutex = null;
		EventWaitHandle? changedEvent = null;
		var ownsMutex = false;
		var waitingForMutex = false;

		try
		{
			mutex = new Mutex(false, MutexName);

			// 设置页切换后置位这个事件；同一登录会话里只有一个普通权限的 Server 在等它
			changedEvent = new EventWaitHandle(false, EventResetMode.AutoReset, DefaultFileManagerHelpers.ChangedEventName);

			// 先为本线程建立消息队列
			PInvoke.PeekMessage(out _, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_NOREMOVE);

			var handles = new HANDLE[3];
			var reevaluate = true;
			var trigger = "钩子线程启动";
			while (true)
			{
				if (reevaluate)
				{
					reevaluate = false;

					// 每次判定都记录来源和结果（结果没变也记），切换设置后钩子是否跟上可以直接从日志看出
					var isDefault = DefaultFileManagerHelpers.IsSetAsDefaultFileManager();
					if (isDefault)
						Program.Logger.LogInformation("[WinEHook] 判定（{Trigger}）：已设为默认文件管理器，接管 Win+E", trigger);
					else
						Program.Logger.LogInformation("[WinEHook] 判定（{Trigger}）：未设为默认文件管理器，不拦截 Win+E", trigger);

					if (isDefault)
					{
						if (hook.IsNull)
						{
							if (!ownsMutex)
							{
								ownsMutex = TryAcquire(mutex);
								if (!ownsMutex && !waitingForMutex)
									Program.Logger.LogInformation("[WinEHook] 另一个进程已持有 Win+E 钩子，等它释放后再接管");

								waitingForMutex = !ownsMutex;
							}

							// 安装失败时释放互斥体，等下次设置变化再重试
							if (ownsMutex && !InstallHook())
							{
								mutex.ReleaseMutex();
								ownsMutex = false;
							}
						}
					}
					else
					{
						if (!hook.IsNull)
							UninstallHook("已取消默认文件管理器");

						if (ownsMutex)
						{
							mutex.ReleaseMutex();
							ownsMutex = false;
						}

						waitingForMutex = false;
					}
				}

				var count = 0;
				handles[count++] = new HANDLE(stop.SafeWaitHandle.DangerousGetHandle());

				var changedIndex = count;
				handles[count++] = new HANDLE(changedEvent.SafeWaitHandle.DangerousGetHandle());

				var mutexIndex = -1;
				if (waitingForMutex)
				{
					mutexIndex = count;
					handles[count++] = new HANDLE(mutex.SafeWaitHandle.DangerousGetHandle());
				}

				var result = (uint)PInvoke.MsgWaitForMultipleObjectsEx(
					handles.AsSpan(0, count),
					PInvoke.INFINITE,
					QUEUE_STATUS_FLAGS.QS_ALLINPUT,
					MSG_WAIT_FOR_MULTIPLE_OBJECTS_EX_FLAGS.MWMO_INPUTAVAILABLE);

				if (result == (uint)WAIT_EVENT.WAIT_OBJECT_0)
					break;

				if (result == (uint)WAIT_EVENT.WAIT_OBJECT_0 + (uint)count)
				{
					// 有消息待处理；钩子回调就在 PeekMessage 内部被调用
					while (PInvoke.PeekMessage(out var msg, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE))
						PInvoke.DispatchMessage(in msg);
				}
				else if (mutexIndex >= 0 &&
					(result == (uint)WAIT_EVENT.WAIT_OBJECT_0 + (uint)mutexIndex || result == (uint)WAIT_EVENT.WAIT_ABANDONED_0 + (uint)mutexIndex))
				{
					// 等到了互斥体：之前的持有者已释放或已退出，由本进程接管
					ownsMutex = true;
					waitingForMutex = false;
					Program.Logger.LogInformation("[WinEHook] 之前持有钩子的进程已释放，本进程接管");
					trigger = "取得互斥体";
					reevaluate = true;
				}
				else if (result == (uint)WAIT_EVENT.WAIT_OBJECT_0 + (uint)changedIndex)
				{
					// 设置页切换了「设为默认文件管理器」
					trigger = "设置页通知";
					reevaluate = true;
				}
				else
				{
					Program.Logger.LogError("[WinEHook] 等待失败（返回值 {Result}，错误码 {Error}），钩子线程退出", result, Marshal.GetLastPInvokeError());
					break;
				}
			}
		}
		catch (Exception ex)
		{
			Program.Logger.LogError(ex, "[WinEHook] 钩子线程异常退出，Win+E 恢复为打开资源管理器");
		}
		finally
		{
			if (!hook.IsNull)
				UninstallHook("钩子线程结束");

			if (ownsMutex)
				mutex!.ReleaseMutex();

			mutex?.Dispose();
			changedEvent?.Dispose();
		}
	}

	/// <summary>
	/// 尝试立即取得互斥体。
	/// </summary>
	private static bool TryAcquire(Mutex mutex)
	{
		try
		{
			return mutex.WaitOne(0);
		}
		catch (AbandonedMutexException)
		{
			// 之前的持有者没释放就退出了，互斥体已归本线程所有
			Program.Logger.LogInformation("[WinEHook] 之前持有钩子的进程未正常释放就已退出，本进程接管");
			return true;
		}
	}

	/// <summary>
	/// 在当前线程上安装 WH_KEYBOARD_LL 钩子，失败时记录错误码。
	/// </summary>
	private static unsafe bool InstallHook()
	{
		isSuppressingE = false;
		hook = PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_KEYBOARD_LL, &LowLevelKeyboardProc, PInvoke.GetModuleHandle(default(PCWSTR)), 0);
		if (hook.IsNull)
		{
			Program.Logger.LogError("[WinEHook] 安装 WH_KEYBOARD_LL 钩子失败，错误码 {Error}；Win+E 仍会打开资源管理器", Marshal.GetLastPInvokeError());
			return false;
		}

		Program.Logger.LogInformation("[WinEHook] 已安装 Win+E 钩子（进程 {ProcessId}，线程 {ThreadId}）", Environment.ProcessId, PInvoke.GetCurrentThreadId());
		return true;
	}

	/// <summary>
	/// 卸下钩子。
	/// </summary>
	private static void UninstallHook(string reason)
	{
		if (PInvoke.UnhookWindowsHookEx(hook))
			Program.Logger.LogInformation("[WinEHook] 已卸载 Win+E 钩子（{Reason}）", reason);
		else
			Program.Logger.LogWarning("[WinEHook] 卸载 Win+E 钩子失败（{Reason}），错误码 {Error}", reason, Marshal.GetLastPInvokeError());

		hook = HHOOK.Null;
		isSuppressingE = false;
	}

	/// <summary>
	/// 低级键盘钩子回调。
	/// 只关心 E 键：按住左或右 Win、且没有同时按 Ctrl、Alt、Shift 时，吞掉这次 E 的按下和抬起；
	/// 其他按键一律放行，也不记录。
	/// 回调受 LowLevelHooksTimeout 限制，这里只做判断，打开窗口投递到 Server 的调度线程异步执行。
	/// </summary>
	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
	private static unsafe LRESULT LowLevelKeyboardProc(int nCode, WPARAM wParam, LPARAM lParam)
	{
		if (nCode == (int)PInvoke.HC_ACTION)
		{
			var info = (KBDLLHOOKSTRUCT*)lParam.Value;

			// 本钩子注入的占位键直接放行
			if (info->dwExtraInfo != InjectedKeyMarker && info->vkCode == (uint)VIRTUAL_KEY.VK_E)
			{
				if ((info->flags & KBDLLHOOKSTRUCT_FLAGS.LLKHF_UP) != 0)
				{
					// 吞掉与被拦截的那次按下配对的抬起
					if (isSuppressingE)
					{
						isSuppressingE = false;
						return new LRESULT(1);
					}
				}
				else if (isSuppressingE)
				{
					// 按住不放产生的自动重复，同样吞掉，但不再开窗口
					return new LRESULT(1);
				}
				else if (IsWinWithoutOtherModifiersDown())
				{
					isSuppressingE = true;

					// E 被吞掉后，系统只看到 Win 的按下和抬起，会当成单按 Win 弹出开始菜单；
					// 在 Win 抬起之前注入一次占位键，让系统认为这是一次组合键
					InjectDummyKey();
					RequestOpenWindow();
					return new LRESULT(1);
				}
			}
		}

		return PInvoke.CallNextHookEx(hook, nCode, wParam, lParam);
	}

	/// <summary>
	/// 左或右 Win 已按下，且 Ctrl、Alt、Shift 都没按下。
	/// </summary>
	private static bool IsWinWithoutOtherModifiersDown()
		=> (IsKeyDown(VIRTUAL_KEY.VK_LWIN) || IsKeyDown(VIRTUAL_KEY.VK_RWIN)) &&
			!IsKeyDown(VIRTUAL_KEY.VK_CONTROL) &&
			!IsKeyDown(VIRTUAL_KEY.VK_MENU) &&
			!IsKeyDown(VIRTUAL_KEY.VK_SHIFT);

	private static bool IsKeyDown(VIRTUAL_KEY key)
		=> (PInvoke.GetAsyncKeyState((int)key) & 0x8000) != 0;

	/// <summary>
	/// 注入一次带标记的占位键按下和抬起。
	/// </summary>
	private static unsafe void InjectDummyKey()
	{
		Span<INPUT> inputs = stackalloc INPUT[2];
		inputs.Clear();
		inputs[0].type = INPUT_TYPE.INPUT_KEYBOARD;
		inputs[0].ki.wVk = DummyKey;
		inputs[0].ki.dwExtraInfo = InjectedKeyMarker;
		inputs[1] = inputs[0];
		inputs[1].ki.dwFlags = KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP;

		// 失败时只记下错误码，和本次拦截的日志一起在调度线程上写出
		if (PInvoke.SendInput(inputs, sizeof(INPUT)) != (uint)inputs.Length)
			Volatile.Write(ref injectError, Marshal.GetLastPInvokeError());
	}

	/// <summary>
	/// 把打开窗口投递到 Server 的调度线程。
	/// 本方法在钩子回调里执行，异常逃出回调会让进程直接崩溃，所以这里全部兜住并记日志。
	/// </summary>
	private static void RequestOpenWindow()
	{
		try
		{
			if (dispatcherQueue?.TryEnqueue(OpenWindowHandler) is true)
				return;

			Program.Logger.LogError("[WinEHook] 拦截到 Win+E，但 Server 调度线程已关闭，未能打开窗口");
		}
		catch (Exception ex)
		{
			Program.Logger.LogError(ex, "[WinEHook] 拦截到 Win+E，但投递打开窗口的请求失败");
		}
	}

	/// <summary>
	/// 在 Server 调度线程上通过 files-dev: 协议激活 Files，效果与原来注册表方式的 Win+E 一致：
	/// Files 走 MainWindow.InitializeApplicationAsync 里的无参协议激活分支，打开新窗口（或按设置在已有窗口中打开）并切到前台。
	/// </summary>
	private static async void OpenFilesWindow()
	{
		try
		{
			Program.Logger.LogInformation("[WinEHook] 拦截到 Win+E，打开 Files");

			var error = Interlocked.Exchange(ref injectError, 0);
			if (error != 0)
				Program.Logger.LogWarning("[WinEHook] 注入占位键失败，错误码 {Error}；松开 Win 时开始菜单可能会弹出", error);

			// 占位键是本进程刚注入的输入，本进程此时可以放开前台限制，让被激活的 Files 把窗口切到前台
			if (!PInvoke.AllowSetForegroundWindow(PInvoke.ASFW_ANY))
				Program.Logger.LogWarning("[WinEHook] AllowSetForegroundWindow 失败，错误码 {Error}；新窗口可能不在前台", Marshal.GetLastPInvokeError());

			if (await Launcher.LaunchUriAsync(ActivationUri).AsTask())
				Program.Logger.LogInformation("[WinEHook] 已通过 files-dev: 协议激活 Files");
			else
				Program.Logger.LogError("[WinEHook] 通过 files-dev: 协议激活 Files 失败（LaunchUriAsync 返回 false）");
		}
		catch (Exception ex)
		{
			Program.Logger.LogError(ex, "[WinEHook] 打开 Files 窗口时出错");
		}
	}
}

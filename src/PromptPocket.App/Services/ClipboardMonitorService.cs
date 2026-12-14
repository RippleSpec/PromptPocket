using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Clipboard = System.Windows.Clipboard;

namespace PromptPocket.Services;

public sealed class ClipboardMonitorService : IDisposable
{
    private const int WmClipboardUpdate = 0x031D;
    private const int RecentFingerprintLimit = 128;
    private const int RecentOwnTextLimit = 32;
    private const long OwnTextGracePeriodMilliseconds = 5_000;
    private const int MaxTextLength = 100_000;
    private readonly HwndSource _source;
    private readonly HashSet<string> _seen = [];
    private readonly Queue<string> _seenOrder = new();
    private readonly List<(string Fingerprint, long ExpiresAt)> _recentOwnTexts = [];
    private DispatcherOperation? _pendingRead;
    private uint _lastHandledSequence;
    private bool _disposed;

    public bool IsEnabled { get; private set; }
    public int AcceptedCount { get; private set; }
    public int DuplicateCount { get; private set; }
    public int OwnWriteCount { get; private set; }
    public event EventHandler? StateChanged;
    public event Action<string>? TextCaptured;
    public event Action<string>? DecisionChanged;

    public ClipboardMonitorService(IntPtr windowHandle)
    {
        _source = HwndSource.FromHwnd(windowHandle)
            ?? throw new InvalidOperationException("无法获取剪贴板消息窗口。");
        if (!AddClipboardFormatListener(windowHandle))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "无法注册剪贴板监听。");
        }

        _source.AddHook(WindowProcedure);
    }

    public void SetEnabled(bool enabled)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsEnabled == enabled)
        {
            return;
        }

        IsEnabled = enabled;
        DecisionChanged?.Invoke(enabled ? "监听已开启，等待新的复制内容。" : "监听已暂停，不会显示识别提醒。");
        _recentOwnTexts.Clear();
        // Do not treat the clipboard content that predates enabling as a new capture.
        _lastHandledSequence = enabled ? GetClipboardSequenceNumber() : 0;

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ResetRecentTextHistory()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _seen.Clear();
        _seenOrder.Clear();
        _lastHandledSequence = GetClipboardSequenceNumber();
    }

    public void ForgetText(string text)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var fingerprint = Fingerprint(text);
        _recentOwnTexts.RemoveAll(item => item.Fingerprint == fingerprint);
        if (!_seen.Remove(fingerprint)) return;
        var remaining = _seenOrder.Where(item => item != fingerprint).ToArray();
        _seenOrder.Clear();
        foreach (var item in remaining) _seenOrder.Enqueue(item);
    }

    public void WriteOwnText(string text)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Clipboard.SetText(text);
        if (!IsEnabled)
        {
            return;
        }

        // Posted update messages can outlive SetText. Remember both this clipboard
        // revision and its normalized text so repeated/delayed updates stay internal.
        _lastHandledSequence = GetClipboardSequenceNumber();
        PruneOwnTexts();
        _recentOwnTexts.Add((Fingerprint(text), Environment.TickCount64 + OwnTextGracePeriodMilliseconds));
        if (_recentOwnTexts.Count > RecentOwnTextLimit)
        {
            _recentOwnTexts.RemoveAt(0);
        }

        OwnWriteCount++;
        DecisionChanged?.Invoke("PP 自己写入剪贴板，已跳过识别。");
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private IntPtr WindowProcedure(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmClipboardUpdate && IsEnabled && !_disposed && _pendingRead is null)
        {
            // Clipboard access can wait on another application. Let user input run before a queued read.
            _pendingRead = _source.Dispatcher.InvokeAsync(ReadClipboardText, DispatcherPriority.Background);
        }

        return IntPtr.Zero;
    }

    private void ReadClipboardText()
    {
        _pendingRead = null;
        if (!IsEnabled || _disposed)
        {
            return;
        }

        var sequence = GetClipboardSequenceNumber();
        if (sequence != 0 && sequence == _lastHandledSequence)
        {
            return;
        }

        string text;
        try
        {
            if (!Clipboard.ContainsText())
            {
                DecisionChanged?.Invoke("剪贴板内容不是文本，已跳过。");
                return;
            }

            text = Clipboard.GetText();
        }
        catch (ExternalException)
        {
            // Another process may temporarily lock the clipboard. The next change can still be read.
            return;
        }

        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxTextLength)
        {
            DecisionChanged?.Invoke("文本为空或超过长度上限，已跳过。");
            _lastHandledSequence = sequence;
            return;
        }

        var fingerprint = Fingerprint(text);
        PruneOwnTexts();
        if (_recentOwnTexts.Any(item => item.Fingerprint == fingerprint))
        {
            DecisionChanged?.Invoke("PP 自己复制过这段内容，已跳过。");
            _lastHandledSequence = sequence;
            return;
        }

        if (!_seen.Add(fingerprint))
        {
            DuplicateCount++;
            DecisionChanged?.Invoke("最近复制过相同文本，监听器已过滤；退出并重开 PP 后会清除近期记录。");
        }
        else
        {
            _seenOrder.Enqueue(fingerprint);
            while (_seenOrder.Count > RecentFingerprintLimit)
            {
                _seen.Remove(_seenOrder.Dequeue());
            }

            AcceptedCount++;
            DecisionChanged?.Invoke("收到新文本，正在检查识别规则。");
            TextCaptured?.Invoke(text);
        }

        _lastHandledSequence = sequence;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string Fingerprint(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            text.Replace("\r\n", "\n").Replace('\r', '\n'))));

    private void PruneOwnTexts()
    {
        var now = Environment.TickCount64;
        _recentOwnTexts.RemoveAll(item => item.ExpiresAt <= now);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _pendingRead?.Abort();
        _pendingRead = null;
        RemoveClipboardFormatListener(_source.Handle);
        _source.RemoveHook(WindowProcedure);
        _seen.Clear();
        _recentOwnTexts.Clear();
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();
}

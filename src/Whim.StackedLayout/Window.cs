using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Win32.Foundation;

namespace Whim.StackedLayout;

/// <inheritdoc cref="IWindow"/>
/// <summary>
/// Represents a window in the stacked layout.
/// </summary>
public class Window : IWindow
{
	private readonly HWND _handle;

	/// <inheritdoc/>
	public HWND Handle => _handle;

	/// <inheritdoc/>
	public string Title => "Window Title";

	/// <inheritdoc/>
	public string WindowClass => "WhimWindow";

	/// <inheritdoc/>
	public bool IsUwp => false;

	/// <inheritdoc/>
	public IRectangle<int> Rectangle => new Rectangle<int>(0, 0, 100, 100);

	/// <inheritdoc/>
	public int ProcessId => 1234;

	/// <inheritdoc/>
	public string? ProcessFileName => "myapp.exe";

	/// <inheritdoc/>
	public string? ProcessFilePath => "C:\\myapp.exe";

	/// <inheritdoc/>
	public bool IsFocused => false;

	/// <inheritdoc/>
	public bool IsMinimized => false;

	/// <inheritdoc/>
	public bool IsMaximized => false;

	/// <inheritdoc/>
	public void Focus() { }

	/// <inheritdoc/>
	public void Hide() { }

	/// <inheritdoc/>
	public void ShowNormal() { }

	/// <inheritdoc/>
	public void ShowMaximized() { }

	/// <inheritdoc/>
	public void ShowMinimized() { }

	/// <inheritdoc/>
	public void Restore() { }

	/// <inheritdoc/>
	public void Close() { }

	/// <inheritdoc/>
	public void BringToTop() { }

	/// <inheritdoc/>
	public BitmapImage? GetIcon() => null;

	/// <inheritdoc/>
	public override string ToString() => $"Window {Handle}";

	/// <summary>
	/// Constructor for the <see cref="Window"/> implementation.
	/// </summary>
	/// <param name="hwnd"></param>
	private Window(HWND hwnd)
	{
		_handle = hwnd;
	}

	/// <summary>
	/// Creates a new <see cref="Window"/> instance with the given handle.
	/// </summary>
	/// <param name="hwnd">The handle of the window.</param>
	/// <returns>A new <see cref="Window"/> instance.</returns>
	public static Window Create(HWND hwnd) => new(hwnd);
}

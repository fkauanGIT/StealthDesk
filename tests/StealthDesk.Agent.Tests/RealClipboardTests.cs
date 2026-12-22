using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using StealthDesk.DesktopClient;

namespace StealthDesk.Agent.Tests;

/// <summary>
/// Reading clipboard text through <see cref="WindowsClipboard"/>. A CF_UNICODETEXT value is a movable global memory
/// handle, not a pointer to the text: the handle has to be locked to reach the text. For a freshly allocated movable
/// block the handle really differs from its pointer, so reading the handle directly returns the handle table entry.
/// The real clipboard on current Windows copies the text into its own storage and hands back a handle that already
/// equals its pointer, so the end-to-end path can't show the bug here; the unit test below sets up the movable handle
/// directly, which it can. Needs Windows and a desktop with a clipboard.
/// </summary>
[SupportedOSPlatform("windows6.1")]
public sealed class RealClipboardTests
{
  private const uint CF_UNICODETEXT = 13;
  private const uint GMEM_MOVEABLE = 0x0002;

  public RealClipboardTests()
  {
    Assert.SkipUnless(OperatingSystem.IsWindowsVersionAtLeast(6, 1), "The clipboard is read with Win32 calls.");
  }

  [Fact]
  public void AMovableHandle_WhoseHandleDiffersFromItsPointer_ReadsBackAsText()
  {
    var bytes = Encoding.Unicode.GetBytes("hello\0");
    var handle = GlobalAlloc(GMEM_MOVEABLE, (nuint)bytes.Length);
    Assert.NotEqual(nint.Zero, handle);
    try
    {
      var pointer = GlobalLock(handle);
      Assert.NotEqual(nint.Zero, pointer);

      // The whole point of the bug: a movable handle is a handle table entry, not the text pointer. If this ever
      // stops holding on some Windows build, the direct-read bug couldn't happen there anyway.
      Assert.NotEqual(handle, pointer);

      Marshal.Copy(bytes, 0, pointer, bytes.Length);
      GlobalUnlock(handle);

      // Reading the handle directly would return garbage; locking it returns the text.
      Assert.Equal("hello", WindowsClipboard.ReadUnicodeText(handle));
    }
    finally
    {
      GlobalFree(handle);
    }
  }

  [Fact]
  public void ALongMovableValue_ReadsBack_WithoutTruncationOrATrailingNul()
  {
    // Long enough that the allocation GlobalSize reports is likely rounded up past the text and its terminator.
    var text = new string('z', 5000) + " é testado";
    var bytes = Encoding.Unicode.GetBytes(text + '\0');
    var handle = GlobalAlloc(GMEM_MOVEABLE, (nuint)bytes.Length);
    Assert.NotEqual(nint.Zero, handle);
    try
    {
      var pointer = GlobalLock(handle);
      Marshal.Copy(bytes, 0, pointer, bytes.Length);
      GlobalUnlock(handle);

      Assert.Equal(text, WindowsClipboard.ReadUnicodeText(handle));
    }
    finally
    {
      GlobalFree(handle);
    }
  }

  [Fact]
  public async Task TextOnTheClipboard_ReadsBack_EndToEnd()
  {
    Assert.SkipWhen(GdiScreenCapture.ListDisplays().Count == 0, "This session has no desktop with a clipboard.");
    var clipboard = new WindowsClipboard(NullLogger<WindowsClipboard>.Instance);

    await clipboard.SetTextAsync("round trip");
    var read = await clipboard.GetTextAsync();

    Assert.Equal("round trip", read);
  }

  [DllImport("kernel32.dll", SetLastError = true)]
  private static extern nint GlobalAlloc(uint uFlags, nuint dwBytes);

  [DllImport("kernel32.dll", SetLastError = true)]
  private static extern nint GlobalLock(nint hMem);

  [DllImport("kernel32.dll", SetLastError = true)]
  [return: MarshalAs(UnmanagedType.Bool)]
  private static extern bool GlobalUnlock(nint hMem);

  [DllImport("kernel32.dll", SetLastError = true)]
  private static extern nint GlobalFree(nint hMem);
}

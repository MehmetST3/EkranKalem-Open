using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using static EkranKalem.Streaming.WindowsPen;
using static EkranKalem.Streaming.SyntheticPointer;

namespace EkranKalem.Streaming;

internal sealed class WindowsTouch : IDisposable
{
    private const int ContactLimit = TouchPacket.ContactLimit;
    private const uint TouchPointer = 2;
    private const uint FeedbackDefault = 1;

    private readonly WindowsMonitor _monitor;
    private readonly (int X, int Y) _origin;
    private readonly IntPtr _device;
    private readonly PointerTypeInfo[] _frame = new PointerTypeInfo[ContactLimit];
    private readonly Contact[] _active = new Contact[ContactLimit];
    private int _activeCount;
    private long _lastInjection;

    public WindowsTouch(WindowsMonitor monitor)
    {
        _monitor = monitor;
        _origin = GetMonitorOrigin(monitor);
        _device = CreateSyntheticPointerDevice(TouchPointer, ContactLimit, FeedbackDefault);
        if (_device == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    public bool Apply(ReadOnlySpan<byte> packet)
    {
        Span<TouchContact> decoded = stackalloc TouchContact[ContactLimit];
        if (!TouchPacket.TryDecode(packet, decoded, out int count, out bool canceled))
            return false;

        if (canceled)
        {
            CancelContacts();
            return true;
        }

        Span<Contact> contacts = stackalloc Contact[ContactLimit];
        for (int index = 0; index < count; index++)
        {
            var (id, x, y) = decoded[index];
            var position = new Pixel(_origin.X + Scale(x, _monitor.Width), _origin.Y + Scale(y, _monitor.Height));
            contacts[index] = new Contact(id, position);
        }

        // Lift a removed contact at its last coordinates. Android sends a separate frame
        // for each down/up; reject replacements that would exceed the device frame size.
        int removed = 0;
        for (int index = 0; index < _activeCount; index++)
            if (Find(contacts[..count], _active[index].Id) < 0) removed++;
        if (count + removed > ContactLimit)
            return false;

        int frames = 0;
        for (int index = 0; index < _activeCount; index++)
            if (Find(contacts[..count], _active[index].Id) < 0)
                _frame[frames++] = Frame(_active[index], Up);
        for (int index = 0; index < count; index++)
        {
            uint flags = Find(_active.AsSpan(0, _activeCount), contacts[index].Id) < 0 ? Down : Update;
            _frame[frames++] = Frame(contacts[index], flags | InRange | InContact);
        }

        Inject(frames);
        contacts[..count].CopyTo(_active);
        _activeCount = count;
        return true;
    }

    public void Dispose()
    {
        try { CancelContacts(); }
        catch (Win32Exception) { /* Destroying the device also discards its contact state. */ }
        finally { DestroySyntheticPointerDevice(_device); }
    }

    private void CancelContacts()
    {
        for (int index = 0; index < _activeCount; index++)
            _frame[index] = Frame(_active[index], Up | Canceled);
        Inject(_activeCount);
        _activeCount = 0;
    }

    private void Inject(int count)
    {
        if (count == 0) return;
        WaitForFrame(_lastInjection);
        if (!InjectSyntheticPointerInput(_device, _frame, (uint)count))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        _lastInjection = Stopwatch.GetTimestamp();
    }

    private static PointerTypeInfo Frame(Contact contact, uint flags) => new()
    {
        Type = TouchPointer,
        Value = new PointerUnion
        {
            Touch = new TouchInfo
            {
                Info = new PointerInfo { Type = TouchPointer, Id = contact.Id, Flags = flags, Position = contact.Position },
            },
        },
    };

    private static int Find(ReadOnlySpan<Contact> contacts, byte id)
    {
        for (int index = 0; index < contacts.Length; index++)
            if (contacts[index].Id == id) return index;
        return -1;
    }

    private readonly record struct Contact(byte Id, Pixel Position);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InjectSyntheticPointerInput(IntPtr device, [In] PointerTypeInfo[] contacts, uint count);
}

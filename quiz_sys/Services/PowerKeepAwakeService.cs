using System.Runtime.InteropServices;

namespace quiz_sys.Services;

public sealed class PowerKeepAwakeService
{
    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;

    private bool _enabled;

    public void Enable()
    {
        if (_enabled)
        {
            return;
        }

        try
        {
            SetThreadExecutionState(EsContinuous | EsSystemRequired);
            _enabled = true;
        }
        catch
        {
            // Power management is best-effort.
        }
    }

    public void Disable()
    {
        if (!_enabled)
        {
            return;
        }

        try
        {
            SetThreadExecutionState(EsContinuous);
        }
        catch
        {
            // Ignore.
        }
        finally
        {
            _enabled = false;
        }
    }

    [DllImport("kernel32.dll", SetLastError = false)]
    private static extern uint SetThreadExecutionState(uint esFlags);
}

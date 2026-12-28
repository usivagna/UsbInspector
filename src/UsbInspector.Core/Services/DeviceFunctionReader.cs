using UsbInspector.Core.Interop;
using UsbInspector.Core.Models;
using Windows.Win32;

namespace UsbInspector.Core.Services;

/// <summary>
/// Lists the software functions Windows created for a USB device by walking its child devnodes. This is
/// what connects a physical gadget to names people meet elsewhere, such as COM5 or "HID Keyboard Device".
/// </summary>
public static class DeviceFunctionReader
{
    private const int MaxDepth = 5;
    private const int MaxFunctions = 64;

    public static void Read(UsbNode device)
    {
        if (device.DevInst != 0)
        {
            AddChildren(device, device.DevInst, 1);
        }
    }

    private static void AddChildren(UsbNode device, uint parent, int depth)
    {
        uint? child = CmDevice.GetChild(parent);
        while (child is uint devInst && device.Functions.Count < MaxFunctions)
        {
            device.Functions.Add(Describe(devInst, depth));
            if (depth < MaxDepth)
            {
                AddChildren(device, devInst, depth + 1);
            }

            child = CmDevice.GetSibling(devInst);
        }
    }

    private static UsbFunctionInfo Describe(uint devInst, int depth)
    {
        string instanceId = CmDevice.GetDeviceId(devInst);
        return new UsbFunctionInfo
        {
            Name = DevProp.GetString(devInst, PInvoke.DEVPKEY_Device_FriendlyName)
                ?? DevProp.GetString(devInst, PInvoke.DEVPKEY_Device_DeviceDesc)
                ?? instanceId,
            Class = DevProp.GetString(devInst, PInvoke.DEVPKEY_Device_Class),
            Service = DevProp.GetString(devInst, PInvoke.DEVPKEY_Device_Service),
            InstanceId = instanceId,
            ProblemCode = CmDevice.GetStatus(devInst) is { Problem: not 0 } status ? (uint)status.Problem : null,
            Depth = depth,
        };
    }
}

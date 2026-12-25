using System.Security.Cryptography;
using System.Text;
using UsbSwitchboard.App.Services;
using UsbSwitchboard.Core.Models;
using UsbSwitchboard.Core.Native;
using UsbSwitchboard.Core.Safety;
using UsbSwitchboard.Core.Services;
using Xunit;
using Xunit.Abstractions;

namespace UsbSwitchboard.Tests;

public class DeviceIdentityTests
{
    [Fact]
    public void RealSerial_UsesVidPidSerialKey()
    {
        var id = DeviceIdentity.FromInstanceId(@"USB\VID_1B1C&PID_0C39\0600221180009");
        Assert.Equal(@"USB\VID_1B1C&PID_0C39\0600221180009", id.Key);
        Assert.Equal("1B1C", id.Vid);
        Assert.Equal("0C39", id.Pid);
        Assert.Equal("0600221180009", id.Serial);
    }

    [Fact]
    public void GeneratedInstanceId_PreservesLegacyNoHashFormat()
    {
        const string instanceId = @"USB\VID_0DB0&PID_6C09\5&15F63D13&0&3";
        var expectedHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(instanceId)))[..16];

        var id = DeviceIdentity.FromInstanceId(instanceId);
        Assert.Equal($@"USB\VID_0DB0&PID_6C09\NOHASH\{expectedHash}", id.Key);
        Assert.Null(id.Serial);
    }

    [Fact]
    public void NonUsbInstanceId_UsesInstHashFallback()
    {
        const string instanceId = @"ROOT\SYSTEM\0000";
        var id = DeviceIdentity.FromInstanceId(instanceId);
        Assert.StartsWith(@"INST\", id.Key);
        Assert.Null(id.Vid);
        Assert.Null(id.Pid);
    }
}

public class DeviceSafetyAnalyzerTests
{
    private static UsbDeviceInfo MakeDevice(
        string instanceId,
        string? deviceClass = null,
        string? service = null,
        string[]? hardwareIds = null)
        => new()
        {
            InstanceId = instanceId,
            Identity = DeviceIdentity.FromInstanceId(instanceId),
            DevInst = 1,
            DeviceClass = deviceClass,
            Service = service,
            HardwareIds = hardwareIds ?? [],
            Presence = DevicePresence.Present
        };

    [Theory]
    [InlineData(@"PCI\VEN_8086&DEV_7A60\3&11583659&0&A0", "USB", "usbxhci")]
    [InlineData(@"USB\ROOT_HUB30\4&123456&0&0", "USB", "USBHUB3")]
    [InlineData(@"USB\VID_05E3&PID_0610\5&12345&0&1", "USB", "usbhub")]
    public void ControllersAndHubs_AreCritical_CaseInsensitive(string id, string cls, string svc)
    {
        var d = MakeDevice(id, cls, svc, [id]);
        DeviceSafetyAnalyzer.Classify(d);
        Assert.Equal(DeviceSafety.Critical, d.Safety);
    }

    [Fact]
    public void CompositeDeviceWithKeyboardChild_IsCaution()
    {
        var parent = MakeDevice(@"USB\VID_046D&PID_C31C\5&1234&0&2", "USB", "usbccgp", [@"USB\COMPOSITE"]);
        var child = MakeDevice(@"HID\VID_046D&PID_C31C&MI_00\7&1234&0&0000", "Keyboard", "KbdHid");
        parent.Children.Add(child);

        DeviceSafetyAnalyzer.Classify(parent);
        Assert.Equal(DeviceSafety.Caution, parent.Safety);
    }

    [Fact]
    public void MouseService_CaseInsensitive_IsCaution()
    {
        var mouse = MakeDevice(@"HID\VID_046D&PID_C08B\7&1234&0&0000", "HIDClass", "MouHid");
        DeviceSafetyAnalyzer.Classify(mouse);
        Assert.Equal(DeviceSafety.Caution, mouse.Safety);
    }

    [Fact]
    public void GameController_IsNormal()
    {
        var stick = MakeDevice(@"USB\VID_231D&PID_0125\5&15F63D13&0&3", "USB", "usbccgp");
        var hid = MakeDevice(@"HID\VID_231D&PID_0125&MI_00\7&1234&0&0000", "HIDClass", "HidUsb");
        stick.Children.Add(hid);

        DeviceSafetyAnalyzer.Classify(stick);
        Assert.Equal(DeviceSafety.Normal, stick.Safety);
    }
}

public class UsbDeviceInfoTests
{
    [Fact]
    public void ComputeEnabledState_MatchesCfgMgrCodes()
    {
        var d = new UsbDeviceInfo
        {
            InstanceId = @"USB\VID_1234&PID_5678\ABC123",
            Identity = DeviceIdentity.FromInstanceId(@"USB\VID_1234&PID_5678\ABC123"),
            DevInst = 1,
            Presence = DevicePresence.Present,
            PnpStatus = CfgMgr32.DN_STARTED,
            ProblemCode = 0
        };

        Assert.Equal(DeviceEnabledState.Enabled, d.ComputeEnabledState());

        d.ProblemCode = CfgMgr32.CM_PROB_DISABLED;
        Assert.Equal(DeviceEnabledState.Disabled, d.ComputeEnabledState());

        d.ProblemCode = CfgMgr32.CM_PROB_HARDWARE_DISABLED;
        Assert.Equal(DeviceEnabledState.Disabled, d.ComputeEnabledState());

        d.ProblemCode = CfgMgr32.CM_PROB_NEED_RESTART;
        Assert.True(d.NeedsRestart);
        Assert.Equal(DeviceEnabledState.Unknown, d.ComputeEnabledState());

        d.Presence = DevicePresence.NotPresent;
        d.ProblemCode = 0;
        Assert.Equal(DeviceEnabledState.Unknown, d.ComputeEnabledState());
    }

    [Fact]
    public void CfgMgr32_DeviceNodeFlags_MatchWindowsSdk()
    {
        Assert.Equal(0x00002000, CfgMgr32.DN_DISABLEABLE);
        Assert.Equal(0x00004000, CfgMgr32.DN_REMOVABLE);
    }
}

public class DeviceEnumeratorTests
{
    private readonly ITestOutputHelper _output;

    public DeviceEnumeratorTests(ITestOutputHelper output) => _output = output;

    [Theory]
    [InlineData("Port_#0003.Hub_#0001", 3)]
    [InlineData("Port_#0012.Hub_#0002", 12)]
    [InlineData("PCIROOT(0)", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ParsePortNumber_ParsesExpectedValues(string? input, int? expected)
    {
        Assert.Equal(expected, DeviceEnumerator.ParsePortNumber(input));
    }

    [Fact]
    public void DeduplicateDevices_PreservesTwoIdenticalVidPidPhysicalDevices_AndCollapsesChildren()
    {
        var stick1 = new UsbDeviceInfo
        {
            InstanceId = @"USB\VID_231D&PID_0125\PORT_1",
            Identity = DeviceIdentity.FromInstanceId(@"USB\VID_231D&PID_0125\PORT_1"),
            DevInst = 10,
            FriendlyName = "USB Composite Device",
            Presence = DevicePresence.Present,
            ControllerName = "Intel USB 3.20 eXtensible Host Controller"
        };
        var stick1Mi = new UsbDeviceInfo
        {
            InstanceId = @"USB\VID_231D&PID_0125&MI_00\6&1111&0&0000",
            Identity = DeviceIdentity.FromInstanceId(@"USB\VID_231D&PID_0125&MI_00\6&1111&0&0000"),
            DevInst = 11,
            ParentInstanceId = stick1.InstanceId,
            FriendlyName = "VKBsim Gunfighter Left",
            Presence = DevicePresence.Present
        };
        var stick1Hid = new UsbDeviceInfo
        {
            InstanceId = @"HID\VID_231D&PID_0125&MI_00\7&1111&0&0000",
            Identity = DeviceIdentity.FromInstanceId(@"HID\VID_231D&PID_0125&MI_00\7&1111&0&0000"),
            DevInst = 12,
            ParentInstanceId = stick1Mi.InstanceId,
            FriendlyName = "HID-compliant game controller",
            DeviceClass = "HIDClass",
            Presence = DevicePresence.Present
        };

        var stick2 = new UsbDeviceInfo
        {
            InstanceId = @"USB\VID_231D&PID_0125\PORT_2",
            Identity = DeviceIdentity.FromInstanceId(@"USB\VID_231D&PID_0125\PORT_2"),
            DevInst = 20,
            FriendlyName = "VKBsim Gunfighter Right",
            Presence = DevicePresence.Present,
            ControllerName = "Intel USB 3.20 eXtensible Host Controller"
        };

        var result = DeviceEnumerator.DeduplicateDevices([stick1, stick1Mi, stick1Hid, stick2]);

        Assert.Equal(2, result.Count);
        var r1 = Assert.Single(result, d => d.InstanceId == stick1.InstanceId);
        var r2 = Assert.Single(result, d => d.InstanceId == stick2.InstanceId);
        Assert.Equal("VKBsim Gunfighter Left", r1.FriendlyName);
        Assert.Equal("VKBsim Gunfighter Right", r2.FriendlyName);
        Assert.Contains(stick1Mi, r1.Children);
        Assert.Contains(stick1Hid, r1.Children);
    }

    [Fact]
    public void LiveEnumerate_ReturnsRealMetadataWithoutThrowing()
    {
        var enumerator = new DeviceEnumerator();
        var devices = enumerator.Enumerate(includePhantom: false);

        Assert.NotEmpty(devices);
        Assert.Contains(devices, d => !string.IsNullOrEmpty(d.DeviceClass));
        Assert.Contains(devices, d => d.HardwareIds.Length > 0);
        Assert.Contains(devices, d => !string.IsNullOrEmpty(d.ControllerName));
        Assert.Contains(devices, d => d.Safety != DeviceSafety.Critical && d.IsDisableable);

        foreach (var d in devices.Where(d => d.Safety != DeviceSafety.Critical).Take(12))
        {
            _output.WriteLine(
                $"[{d.Safety}] {d.WindowsName} | Class={d.DeviceClass} | Disableable={d.IsDisableable} | Port={d.PortNumber?.ToString() ?? "-"} | Ctrl={d.ControllerName ?? "(none)"} | {d.InstanceId}");
        }
    }
}

public class ConfigOrderTests
{
    [Fact]
    public void MergeSwappedOrder_PreservesHiddenAndDisconnectedKeys()
    {
        var existing = new List<string> { "A", "HIDDEN_1", "B", "DISCONNECTED_1", "C" };
        var visible = new List<string> { "A", "B", "C" };

        var updated = ConfigStore.MergeSwappedOrder(existing, visible, "A", "B");

        Assert.Equal(["B", "HIDDEN_1", "A", "DISCONNECTED_1", "C"], updated);
    }

    [Fact]
    public void MergeSwappedOrder_SeedsNewVisibleKeysBeforeSwapping()
    {
        var existing = new List<string> { "HIDDEN_1" };
        var visible = new List<string> { "A", "B" };

        var updated = ConfigStore.MergeSwappedOrder(existing, visible, "A", "B");

        Assert.Equal(["HIDDEN_1", "B", "A"], updated);
    }
}

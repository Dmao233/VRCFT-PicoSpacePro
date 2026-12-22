using VRCFaceTracking;
using VRCFaceTracking.Core.Library;
using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Sdk;

namespace VRCFT.PicoSpacePro.Sdk;

/// <summary>VRCFaceTracking entry point for PICO Space Pro. All behavior lives in the shared host.</summary>
public sealed class PicoSpaceProTrackingModule : ExtTrackingModule
{
    private readonly TrackingModuleHost _host = new(HeadsetProfile.PicoSpacePro);

    public override (bool SupportsEye, bool SupportsExpression) Supported => (true, true);

    public override (bool eyeSuccess, bool expressionSuccess) Initialize(bool eyeAvailable, bool expressionAvailable)
    {
        var owned = _host.Initialize(eyeAvailable, expressionAvailable, Logger);
        if (owned.eyeSuccess || owned.expressionSuccess) ModuleInformation = _host.Information;
        return owned;
    }

    public override void Update()
    {
        if (Status == ModuleState.Active) _host.Update();
        else Thread.Sleep(25);
    }

    public override void Teardown() => _host.Teardown();
}

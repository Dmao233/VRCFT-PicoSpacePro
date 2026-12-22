using VRCFT.PicoSpacePro.Configuration;

namespace VRCFT.PicoSpacePro.Sdk;

/// <summary>
/// Loads the headset icon stream for VRCFaceTracking ModuleInformation.StaticImages.
/// Prefers an optional on-disk override (&lt;moduleDir&gt;/Assets/&lt;icon&gt;.png) and falls back
/// to the PNG embedded in this module.
/// Returned MemoryStreams are seekable, positioned at 0, and owned by the VRCFT host UI.
/// </summary>
public static class ModuleIconLoader
{
    public static Stream? LoadIconStream(HeadsetProfile headset, string? moduleDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(moduleDirectory))
        {
            string diskOverride = Path.Combine(moduleDirectory, "Assets", headset.IconFileName);
            if (File.Exists(diskOverride))
            {
                try
                {
                    byte[] bytes = File.ReadAllBytes(diskOverride);
                    if (bytes.Length >= 8)
                    {
                        var ms = new MemoryStream(bytes, writable: false) { Position = 0 };
                        return ms;
                    }
                }
                catch
                {
                    // Fall through to embedded resource.
                }
            }
        }

        using Stream? embedded = typeof(ModuleIconLoader).Assembly.GetManifestResourceStream(headset.IconResourceName);
        if (embedded == null)
        {
            return null;
        }

        var buffer = new MemoryStream();
        embedded.CopyTo(buffer);
        buffer.Position = 0;
        return buffer;
    }

    public static List<Stream> LoadStaticImages(HeadsetProfile headset, string? moduleDirectory = null)
    {
        Stream? icon = LoadIconStream(headset, moduleDirectory);
        return icon != null ? [icon] : [];
    }
}

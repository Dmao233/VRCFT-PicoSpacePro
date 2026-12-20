namespace VRCFT.PicoSpacePro.Sdk;

/// <summary>
/// Loads the PICO Space Pro headset icon stream for VRCFaceTracking ModuleInformation.StaticImages.
/// Prefers an optional on-disk override (&lt;moduleDir&gt;/Assets/space-pro-hmd.png) and falls back
/// to the embedded PNG resource (PicoSpaceProModule.Assets.space-pro-hmd.png).
/// Returned MemoryStreams are seekable, positioned at 0, and owned by the VRCFT host UI.
/// </summary>
public static class ModuleIconLoader
{
    public const string EmbeddedIconResourceName = "PicoSpaceProModule.Assets.space-pro-hmd.png";

    public static Stream? LoadIconStream(string? moduleDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(moduleDirectory))
        {
            string diskOverride = Path.Combine(moduleDirectory, "Assets", "space-pro-hmd.png");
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

        using Stream? embedded = typeof(ModuleIconLoader).Assembly.GetManifestResourceStream(EmbeddedIconResourceName);
        if (embedded == null)
        {
            return null;
        }

        var buffer = new MemoryStream();
        embedded.CopyTo(buffer);
        buffer.Position = 0;
        return buffer;
    }

    public static List<Stream> LoadStaticImages(string? moduleDirectory = null)
    {
        Stream? icon = LoadIconStream(moduleDirectory);
        return icon != null ? [icon] : [];
    }
}

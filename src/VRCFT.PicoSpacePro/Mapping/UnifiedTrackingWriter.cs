using VRCFT.PicoSpacePro.Processing;

namespace VRCFT.PicoSpacePro.Mapping;

/// <summary>
/// Host-independent ownership boundary writer ensuring unowned eye/face/external-tongue channels
/// are never overwritten or zeroed.
/// </summary>
public static class UnifiedTrackingWriter
{
    public static void ApplyToBuffers(
        ref ResolvedEyeState leftEye,
        ref ResolvedEyeState rightEye,
        Span<float> unifiedShapeWeights,
        ProcessedTrackingResult processed,
        bool ownsEye,
        bool ownsFace)
    {
        if (ownsEye)
        {
            leftEye = processed.LeftEye;
            rightEye = processed.RightEye;
        }

        if (ownsFace)
        {
            int len = unifiedShapeWeights.Length;
            foreach (int idx in PicoToUnifiedMapper.OwnedFaceUnifiedIndices)
            {
                if (idx < len)
                {
                    unifiedShapeWeights[idx] = processed.UnifiedShapes[idx];
                }
            }

            if (processed.HasExternalTongue)
            {
                foreach (int idx in PicoToUnifiedMapper.ExternalTongueDirectionalIndices)
                {
                    if (idx < len)
                    {
                        unifiedShapeWeights[idx] = processed.UnifiedShapes[idx];
                    }
                }

                if (processed.HasExternalExtendedTongue)
                {
                    foreach (int idx in PicoToUnifiedMapper.ExternalTongueExtendedIndices)
                    {
                        if (idx < len)
                        {
                            unifiedShapeWeights[idx] = processed.UnifiedShapes[idx];
                        }
                    }
                }
            }
        }
    }
}

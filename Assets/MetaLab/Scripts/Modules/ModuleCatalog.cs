using System;

namespace MetaLab
{
    /// <summary>Every module, in display order. Categories appear in the order they are first seen.</summary>
    public static class ModuleCatalog
    {
        public static readonly Type[] Types =
        {
            typeof(PassthroughModule), typeof(PassthroughStyleModule), typeof(VrWorldModule), typeof(PassthroughWindowModule),
            typeof(CameraAccessModule), typeof(BoundaryModule),
            typeof(OcclusionModule), typeof(DepthScanModule), typeof(EnvironmentRaycastModule), typeof(RoomModule), typeof(RoomQueryModule), typeof(RoomPhysicsModule),
            typeof(RoomNavigationModule), typeof(SpaceMapModule),
            typeof(DestructibleRoomModule), typeof(RoomGuardianModule),
            typeof(AnchorsModule), typeof(QrModule), typeof(KeyboardTrackingModule), typeof(ColocationModule),
            typeof(HandsModule), typeof(MicrogestureModule), typeof(FastMotionModule), typeof(WideMotionModule), typeof(MultimodalModule), typeof(CapsenseModule), typeof(HandPredictionModule), typeof(InteractionModule),
            typeof(MirrorModule), typeof(BodyModule), typeof(FaceModule),
            typeof(ControllerModule), typeof(SystemControllerModelsModule), typeof(HapticsModule), typeof(HapticClipsModule), typeof(HapticTextureModule), typeof(DrawingModule),
            typeof(DisplayModule), typeof(FoveationModule), typeof(SpaceWarpModule), typeof(PerformanceModule), typeof(LayersModule),
            typeof(SpatialAudioModule), typeof(SystemModule), typeof(SupportModule),
        };

        public const string Passthrough = "Passthrough";
        public const string Space = "Room & depth";
        public const string Track = "Anchors";
        public const string Hands = "Hands";
        public const string Body = "Body & mirror";
        public const string Controllers = "Controllers";
        public const string Display = "Display";
        public const string System = "Audio & system";
    }
}

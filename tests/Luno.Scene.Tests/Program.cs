// The ported tests of internal/scene, registered as the Go test names they
// came from.

using Luno.Scene.Tests;
using Luno.Testing;

namespace Luno.Scene.Tests;

internal static class Program
{
    private static int Main()
    {
        // scene_test.go
        Test.Run("TestPremul", SceneTests.TestPremul);
        Test.Run("TestRectContains", SceneTests.TestRectContains);
        Test.Run("TestHasStopsAndBorder", SceneTests.TestHasStopsAndBorder);
        Test.Run("TestInnerRadii", SceneTests.TestInnerRadii);
        Test.Run("TestCorners", SceneTests.TestCorners);

        // atlas_test.go
        Test.Run("TestAtlasZones", AtlasTests.TestAtlasZones);
        Test.Run("TestAtlasPutClearsPadding", AtlasTests.TestAtlasPutClearsPadding);
        Test.Run("TestAtlasRepackAndGrow", AtlasTests.TestAtlasRepackAndGrow);

        // damage_test.go
        Test.Run("TestDamageOfNestedTransformedClip", DamageTests.TestDamageOfNestedTransformedClip);
        Test.Run("TestDamageOfClipInRoundedCorners", DamageTests.TestDamageOfClipInRoundedCorners);
        Test.Run("TestDamageOfMaskedClip", DamageTests.TestDamageOfMaskedClip);
        Test.Run("TestDamageOfInstances", DamageTests.TestDamageOfInstances);
        Test.Run("TestDifferInvalidateRelease", DamageTests.TestDifferInvalidateRelease);
        Test.Run("TestDifferMatch", DamageTests.TestDifferMatch);
        Test.Run("TestDifferBounds", DamageTests.TestDifferBounds);
        Test.Run("TestDifferAddBackdrops", DamageTests.TestDifferAddBackdrops);
        Test.Run("TestOutsetEdges", DamageTests.TestOutsetEdges);

        // effect_test.go
        Test.Run("TestShaderLayoutPack", EffectTests.TestShaderLayoutPack);
        Test.Run("TestEffectOpInstances", EffectTests.TestEffectOpInstances);
        Test.Run("TestBackdropOf", EffectTests.TestBackdropOf);
        Test.Run("TestImageBlurSrcAreaSize", EffectTests.TestImageBlurSrcAreaSize);
        Test.Run("TestBlurWeight", EffectTests.TestBlurWeight);
        Test.Run("TestSDRoundRect", EffectTests.TestSDRoundRect);
        Test.Run("TestBackdropImageSample", EffectTests.TestBackdropImageSample);
        Test.Run("TestEffectOpSame", EffectTests.TestEffectOpSame);

        // fold_test.go
        Test.Run("TestFoldTranslations", FoldTests.TestFoldTranslations);
        Test.Run("TestFoldTranslationsConcurrently", FoldTests.TestFoldTranslationsConcurrently);

        // canvas_test.go
        Test.Run("TestSceneReset", CanvasTests.TestSceneReset);
        Test.Run("TestNewImages", CanvasTests.TestNewImages);
        Test.Run("TestSceneEachCanvas", CanvasTests.TestSceneEachCanvas);
        Test.Run("TestSceneBackdropOf", CanvasTests.TestSceneBackdropOf);

        // image_test.go
        Test.Run("TestResizeReusesMemoryUnlessMuchSmaller", ImageTests.TestResizeReusesMemoryUnlessMuchSmaller);

        // oklab_test.go
        Test.Run("TestOklab", OklabTests.TestOklab);
        Test.Run("TestToLinear", OklabTests.TestToLinear);

        // own_test.go
        Test.Run("TestOwn", OwnTests.TestOwn);
        Test.Run("TestOwnTooLarge", OwnTests.TestOwnTooLarge);
        Test.Run("TestOwnStrayGlyph", OwnTests.TestOwnStrayGlyph);
        Test.Run("TestOwnAgain", OwnTests.TestOwnAgain);

        // reset_test.go
        Test.Run("TestOpPointers", ResetTests.TestOpPointers);

        // surface_test.go
        Test.Run("TestYUVToRGB", SurfaceTests.TestYUVToRGB);
        Test.Run("TestSurfaceRGBA", SurfaceTests.TestSurfaceRGBA);
        Test.Run("TestSurfaceHelpers", SurfaceTests.TestSurfaceHelpers);

        // text_test.go
        Test.Run("TestGammaRatios", TextTests.TestGammaRatios);
        Test.Run("TestTextCoverage", TextTests.TestTextCoverage);

        // transform_test.go
        Test.Run("TestAffineCompositionInverseAndSingular", TransformTests.TestAffineCompositionInverseAndSingular);
        Test.Run("TestAffineShortcutsMatch", TransformTests.TestAffineShortcutsMatch);
        Test.Run("TestMovedClip", TransformTests.TestMovedClip);
        Test.Run("TestScaledClipFolds", TransformTests.TestScaledClipFolds);
        Test.Run("TestAffineKeepsWhatIsInFront", TransformTests.TestAffineKeepsWhatIsInFront);
        Test.Run("TestReshaped", TransformTests.TestReshaped);
        Test.Run("TestAffineVectorAt", TransformTests.TestAffineVectorAt);
        Test.Run("TestClipShapeOf", TransformTests.TestClipShapeOf);
        Test.Run("TestClipShapeSame", TransformTests.TestClipShapeSame);

        return Test.Exit();
    }
}

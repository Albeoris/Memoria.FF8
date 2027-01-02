namespace Memoria.FF8.Assets;

/// <summary>Original lesson, browser, and written-test data for rebinding a menu.</summary>
public sealed record NativeTutorialMenuCatalogs(NativeTutorialCatalog Demos, NativeTutorialBrowserCatalog Browser, NativeTutorialExamCatalog Exam);

public sealed partial class GameAssets
{
    public NativeTutorialMenuCatalogs ReadNativeTutorialMenuCatalogs()
    {
        TutorialMenuResources source = new(this);
        return new(nativeTutorials ??= source.ReadDemos(), nativeTutorialBrowser ??= source.ReadBrowser(), nativeTutorialExams ??= source.ReadExam());
    }

    private sealed class TutorialMenuResources(GameAssets assets)
    {
        private byte[]? header;
        private byte[]? content;
        private byte[] Header => header ??= assets.Read("menu", "mngrphd.bin");
        private byte[] Content => content ??= assets.Read("menu", "mngrp.bin");

        public NativeTutorialCatalog ReadDemos()
        {
            return NativeTutorialCatalog.Read(assets.ReadNativeMemory(), Header, Content, assets.Read("main", "init.out"), assets.Read("main", "kernel.bin"), assets.resources.TextLanguage(new("menu/mngrp.bin")), NativeGuardianForceAbilityResource.Read(assets.resources));
        }

        public NativeTutorialBrowserCatalog ReadBrowser()
        {
            return NativeTutorialBrowserCatalog.Read(assets.ReadNativeMemory(), Header, Content, assets.Read("menu", "mtmag.bin"), assets.Read("menu", "mmag.bin"), assets.resources.TextLanguage(new("menu/mngrp.bin")));
        }

        public NativeTutorialExamCatalog ReadExam()
        {
            return NativeTutorialExamCatalog.Read(Header, Content, assets.resources.TextLanguage(new("menu/mngrp.bin"), assets.resources.ResourceLanguage));
        }
    }
}

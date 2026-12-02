using System;
using NUnit.Framework;

namespace MarcAguera.UnityUiAgent.Tests
{
    /// <summary>
    /// The UI_AGENT_TMP symbol from the asmdef versionDefines must match whether the TextMeshPro
    /// assembly is actually loaded in the Editor. Without this, TMP code could be compiled out
    /// while the package is present, or compiled in while it is missing.
    /// </summary>
    [TestFixture]
    public class TmpSupportTests
    {
        [Test]
        public void IsAvailable_MatchesWhetherTextMeshProIsLoaded()
        {
            bool loaded = Type.GetType("TMPro.TMP_Text, Unity.TextMeshPro") != null;

            Assert.AreEqual(loaded, TmpSupport.IsAvailable,
                "UI_AGENT_TMP does not match the TextMeshPro assembly. Check the versionDefines of Editor/MarcAguera.UnityUiAgent.Editor.asmdef and that com.unity.textmeshpro is in Packages/manifest.json.");
        }
    }
}

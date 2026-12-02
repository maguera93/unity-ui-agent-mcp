namespace MarcAguera.UnityUiAgent
{
    /// <summary>
    /// Reports whether TextMeshPro is installed. The flag comes from the versionDefines entry in
    /// the Editor asmdef (symbol UI_AGENT_TMP, defined when com.unity.textmeshpro is present), so
    /// code that needs TMP is compiled only when the package exists and the package stays optional.
    /// </summary>
    static class TmpSupport
    {
#if UI_AGENT_TMP
        public const bool IsAvailable = true;
#else
        public const bool IsAvailable = false;
#endif
    }
}

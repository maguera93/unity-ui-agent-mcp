using System.Runtime.CompilerServices;

// Lets the EditMode tests in Tests/Editor reach internal types such as CommandRegistry.
[assembly: InternalsVisibleTo("MarcAguera.UnityUiAgent.Tests.Editor")]

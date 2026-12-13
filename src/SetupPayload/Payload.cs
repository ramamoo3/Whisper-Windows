namespace WhisperWindows.Setup;

// Keep the compressed app package out of the startup assembly. Load it
// on the install worker after the first window has painted.
public static class Payload
{
    public static System.IO.Stream Open() =>
        typeof(Payload).Assembly.GetManifestResourceStream("WhisperWindows.zip")
        ?? throw new System.IO.InvalidDataException("The installation package is missing.");
}

namespace FluxFlow;

static class AppPaths
{
    public static readonly string DataDir = Create();

    static string Create()
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string dir = Path.Combine(root, "FluxFlow");
        string legacy = Path.Combine(root, "MultiRoblox");   // the folder from before the rename

        if (!Directory.Exists(dir) && Directory.Exists(legacy))
        {
            try
            {
                Directory.Move(legacy, dir);   // keeps saved accounts, settings and logs
            }
            catch
            {
                dir = legacy;   // couldn't move it (in use?): keep using the old folder so nothing is lost
            }
        }

        Directory.CreateDirectory(dir);
        return dir;
    }
}

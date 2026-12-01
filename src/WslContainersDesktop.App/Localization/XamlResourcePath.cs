namespace WslContainersDesktop_App.Localization;

internal static class XamlResourcePath
{
    internal static string FromKey(string key)
    {
        char[] path = key.ToCharArray();
        bool inNamespace = false;
        for (int index = 0; index < path.Length; index++)
        {
            if (path[index] == '[')
                inNamespace = true;
            else if (path[index] == ']')
                inNamespace = false;
            else if (path[index] == '.' && !inNamespace)
                path[index] = '/';
        }
        return new string(path);
    }
}

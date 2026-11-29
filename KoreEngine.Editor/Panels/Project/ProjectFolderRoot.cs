using System.Text.RegularExpressions;

namespace KoreEngine;

public class ProjectFolderRoot
{
    public string DisplayName { get; set; }
    public string FullPath { get; set; }
    public bool ReadOnly { get; set; }
    public bool DefaultOpen { get; set; }

    public ProjectFolderRoot(string displayName, string fullPath, bool readOnly = true, bool defaultOpen = false)
    {
        DisplayName = displayName;
        FullPath = fullPath;
        ReadOnly = readOnly;
        DefaultOpen = defaultOpen;
    }
}

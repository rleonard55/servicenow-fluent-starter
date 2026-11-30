namespace ServiceNowFluent;

internal enum ProjectDestination
{
    VsCode,
    Antigravity,
    Folder
}

internal sealed record EditorHandoff(ProjectDestination Editor, string ResultFile);

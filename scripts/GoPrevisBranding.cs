using Godot;

namespace GoPrevis;

public partial class GoPrevisApp
{
    static string AppVersion=>ProjectSettings.GetSetting("application/config/version","0.34.6").AsString();
    const string AppCopyright="© Petr Sajner 2026";
}

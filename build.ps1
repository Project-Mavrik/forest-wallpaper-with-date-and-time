# Builds Wallpapers.exe with the C# compiler included in Windows. Exit the app first.
param([string]$Out = "$PSScriptRoot\Wallpapers.exe")
$net = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
& "$net\csc.exe" /nologo /target:winexe /optimize+ /platform:anycpu "/out:$Out" "/win32manifest:$PSScriptRoot\src\app.manifest" "/lib:$net,$net\WPF" `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:Microsoft.VisualBasic.dll `
    /r:PresentationCore.dll /r:PresentationFramework.dll /r:WindowsBase.dll /r:System.Xaml.dll `
    "$PSScriptRoot\src\Program.cs" "$PSScriptRoot\src\Live.cs"
exit $LASTEXITCODE

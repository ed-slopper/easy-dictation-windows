# Rebuilds Dictate.exe using the C# compiler included with Windows. Quit Dictate first.
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ /out:"$PSScriptRoot\Dictate.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll "$PSScriptRoot\Dictate.cs" "$PSScriptRoot\Commands.cs"
exit $LASTEXITCODE

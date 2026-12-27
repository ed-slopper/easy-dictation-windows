# Rebuilds Dictate.exe using the C# compiler included with Windows. Quit Dictate first.
$net = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$refs = 'System.Windows.Forms.dll', 'System.Drawing.dll', 'System.Core.dll', 'System.Management.dll', 'Microsoft.CSharp.dll', "$net\WPF\UIAutomationClient.dll", "$net\WPF\UIAutomationTypes.dll", "$net\WPF\WindowsBase.dll" | ForEach-Object { "/r:$_" }
$src = 'Dictate.cs', 'Commands.cs', 'Mouse.cs', 'Windows.cs', 'Tabs.cs', 'Web.cs', 'Chats.cs', 'Custom.cs', 'Hush.cs', 'Media.cs', 'Find.cs', 'Learned.cs', 'Notes.cs', 'Train.cs', 'Trigger.cs' | ForEach-Object { Join-Path $PSScriptRoot $_ }
& "$net\csc.exe" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ "/win32icon:$PSScriptRoot\icon.ico" "/out:$PSScriptRoot\Dictate.exe" $refs $src
exit $LASTEXITCODE

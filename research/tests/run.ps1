# Tests that need neither the game nor Unity. Exit code 0 = all passed.
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$out = "$PSScriptRoot\..\..\bin\tests"
New-Item -ItemType Directory -Force $out | Out-Null
& $csc /nologo /optimize "/out:$out\SeatsTest.exe" "$PSScriptRoot\SeatsTest.cs" "$PSScriptRoot\..\..\src\Seats.cs"
if ($LASTEXITCODE -ne 0) { exit 1 }
& "$out\SeatsTest.exe"
exit $LASTEXITCODE

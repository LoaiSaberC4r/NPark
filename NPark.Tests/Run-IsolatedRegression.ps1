# Run from the solution root on Windows after building Debug. Use a dedicated LocalDB instance.
param(
    [Parameter(Mandatory)] [string] $Instance,
    [Parameter(Mandatory)] [string] $Results,
    [ValidateRange(1, 10)] [int] $Workers = 6,
    [int] $FirstPort = 30990
)
$ErrorActionPreference = 'Stop'
if ($Instance -notmatch '^[a-zA-Z0-9_-]+$') { throw 'Expected a LocalDB instance name.' }
$assembly = (Resolve-Path 'NPark.Tests\bin\Debug\net8.0\NPark.Tests.dll').Path
$directory = (New-Item -ItemType Directory -Path $Results).FullName
$broker = (Get-Command mosquitto.exe).Source
$priorDatabase = $env:ConnectionStrings__Database
$priorSql = $env:NPARK_TEST_SQL
$priorPort = $env:NPARK_TEST_MQTT_PORT
$brokers = @()
$tests = @()
try {
    # The startup environment-override test loads environment variables last. Keep its disposable database.
    Remove-Item Env:ConnectionStrings__Database -ErrorAction SilentlyContinue
    $env:NPARK_TEST_SQL = "Server=(localdb)\$Instance;Integrated Security=True;TrustServerCertificate=True"
    $discovery = dotnet vstest $assembly --ListTests
    if ($LASTEXITCODE) { throw 'Test discovery failed.' }
    $methods = @($discovery | Where-Object { $_ -match '^\s+NPark\.Tests\.' } | ForEach-Object { $_.Trim() })
    if (!$methods.Count) { throw 'Empty discovery.' }
    $methods | Set-Content "$directory\discovery.txt"
    $filters = @(for ($n = 0; $n -lt $Workers; $n++) { ,([Collections.Generic.List[string]]::new()) })
    $index = 0
    foreach ($method in ($methods | ForEach-Object { $_.Split('(')[0] } | Select-Object -Unique)) {
        $filters[$index % $Workers].Add("FullyQualifiedName=$method")
        $index++
    }

    for ($n = 0; $n -lt $Workers; $n++) {
        $port = $FirstPort + $n
        $env:NPARK_TEST_MQTT_PORT = "$port"
        $config = "$directory\broker$n.conf"
        "listener $port 127.0.0.1","allow_anonymous true","persistence false" | Set-Content $config -Encoding ascii
        $brokers += Start-Process $broker -ArgumentList "-c `"$config`"" -WindowStyle Hidden -PassThru `
            -RedirectStandardError "$directory\broker$n.log"
        Start-Sleep -Milliseconds 500
        if ($brokers[-1].HasExited) { throw "Unable to start isolated broker on $port" }
        $filter = $filters[$n] -join '|'
        $filter | Set-Content "$directory\filter$n.txt"
        $arguments = @('vstest', "`"$assembly`"", "`"--TestCaseFilter:$filter`"", "`"--ResultsDirectory:$directory`"",
            "--Logger:trx;LogFileName=group$n.trx", "--Logger:console;verbosity=normal")
        $tests += Start-Process dotnet -ArgumentList $arguments -WindowStyle Hidden -PassThru `
            -RedirectStandardOutput "$directory\group$n.log" -RedirectStandardError "$directory\group$n.err"
    }
    $tests | Wait-Process
    $rows = foreach ($file in Get-ChildItem $directory -Filter 'group*.trx') {
        ([xml](Get-Content -LiteralPath $file.FullName -Raw)).TestRun.Results.UnitTestResult
    }
    $rows | Group-Object outcome | Select-Object Name, Count
    $difference = Compare-Object $methods $rows.testName -CaseSensitive
    if ($difference -or $rows.Count -ne $methods.Count -or ($rows.testId | Sort-Object -Unique).Count -ne $methods.Count) {
        $difference
        throw 'Results do not cover discovery exactly once.'
    }
    if ($tests.Where({ $_.ExitCode -ne 0 }) -or $rows.Where({ $_.outcome -ne 'Passed' })) { throw 'Check TRX results.' }
}
finally {
    foreach ($process in ($tests + $brokers)) {
        if (!$process.HasExited) { Stop-Process -InputObject $process }
    }
    $env:ConnectionStrings__Database = $priorDatabase
    $env:NPARK_TEST_SQL = $priorSql
    $env:NPARK_TEST_MQTT_PORT = $priorPort
}

<#
.SYNOPSIS
    Собирает мод Windhawk (.wh.cpp) в dll той же командой, что Windhawk 1.7.3
    (vscode-windhawk/src/utils/compilerUtils.ts, compileModInternal), и кладёт
    рядом файл с её SHA-256.

.DESCRIPTION
    Ничего не устанавливает и не меняет в папках Windhawk: компилятор только
    запускается, dll пишется в OutDir. Исходник подаётся в stdin как есть
    (байты UTF-8), cwd — папка Compiler, как у Windhawk. Флаги из строки
    @compilerOptions шапки мода добавляются в конец, как у Windhawk.
    Предкомпилированные заголовки (windhawk_pch.h) не используются — на
    результат они не влияют, только на время сборки.

    Компилятор Windhawk (clang-20.exe и др.) — 32-битный и без флага
    LARGEADDRESSAWARE, ему доступно только 2 ГБ памяти, а devtxt-style
    требует больше. Поэтому по умолчанию сборка идёт копией папки Compiler в
    %LOCALAPPDATA%\dev.txt\wh-compiler\<версия движка>, у 32-битных exe
    которой выставлен IMAGE_FILE_LARGE_ADDRESS_AWARE (на 64-битной Windows —
    4 ГБ). Копия готовится сама при первой сборке и при обновлении Windhawk.
    Сам Windhawk не меняется. -UseInstalledCompiler — собирать оригиналом.

.EXAMPLE
    .\build-mod.ps1 .\devtxt-style.wh.cpp
    .\build-mod.ps1 .\devtxt-style.wh.cpp -OutDir D:\out -EngineVersion 1.7.3
    .\build-mod.ps1 .\devtxt-style.wh.cpp -UseInstalledCompiler
#>
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string]$Source,
    [string]$OutDir = (Join-Path ([IO.Path]::GetTempPath()) 'windhawk-mod-build'),
    [string]$WindhawkPath = 'C:\Program Files\Windhawk',
    # Версия движка: папка Engine\<версия>. Пусто — самая новая из имеющихся.
    [string]$EngineVersion = '',
    # По умолчанию берутся из шапки мода (@id, @version).
    [string]$ModId = '',
    [string]$ModVersion = '',
    [ValidateSet('x86_64-w64-mingw32', 'i686-w64-mingw32', 'aarch64-w64-mingw32')]
    [string]$Target = 'x86_64-w64-mingw32',
    # Собирать компилятором из установленного Windhawk (предел 2 ГБ памяти).
    [switch]$UseInstalledCompiler,
    # Где держать копию компилятора с LARGEADDRESSAWARE.
    [string]$CompilerCache = (Join-Path $env:LOCALAPPDATA 'dev.txt\wh-compiler')
)

$ErrorActionPreference = 'Stop'

$Source = (Resolve-Path -LiteralPath $Source).Path
$installedCompiler = Join-Path $WindhawkPath 'Compiler'
if (-not (Test-Path -LiteralPath (Join-Path $installedCompiler 'bin\clang++.exe'))) { throw "Не найден компилятор: $installedCompiler\bin\clang++.exe" }

if (-not $EngineVersion) {
    $EngineVersion = Get-ChildItem -LiteralPath (Join-Path $WindhawkPath 'Engine') -Directory |
        Where-Object { $_.Name -match '^\d+(\.\d+)*$' } |
        Sort-Object { [version]$_.Name } -Descending |
        Select-Object -First 1 -ExpandProperty Name
    if (-not $EngineVersion) { throw "Не найдена папка движка в $WindhawkPath\Engine" }
}
$subfolder = switch ($Target) {
    'x86_64-w64-mingw32' { '64' }
    'i686-w64-mingw32' { '32' }
    'aarch64-w64-mingw32' { 'arm64' }
}
$engineLib = Join-Path $WindhawkPath "Engine\$EngineVersion\$subfolder\windhawk.lib"
if (-not (Test-Path -LiteralPath $engineLib)) { throw "Не найдена библиотека движка: $engineLib" }

Add-Type -TypeDefinition @'
using System;
using System.IO;
public static class DevtxtPe {
    // Выставляет IMAGE_FILE_LARGE_ADDRESS_AWARE у 32-битного (i386) PE и
    // пересчитывает контрольную сумму, если она была ненулевой. Возвращает
    // false, если файл не 32-битный exe/dll.
    public static bool SetLargeAddressAware(string path) {
        byte[] b = File.ReadAllBytes(path);
        if (b.Length < 0x40 || b[0] != 'M' || b[1] != 'Z') return false;
        int pe = BitConverter.ToInt32(b, 0x3c);
        if (pe <= 0 || pe + 24 + 68 > b.Length || BitConverter.ToUInt32(b, pe) != 0x4550) return false;
        if (BitConverter.ToUInt16(b, pe + 4) != 0x14c) return false;
        ushort ch = BitConverter.ToUInt16(b, pe + 22);
        ch |= 0x20;
        b[pe + 22] = (byte)ch; b[pe + 23] = (byte)(ch >> 8);
        int sumOff = pe + 24 + 64;
        if (BitConverter.ToUInt32(b, sumOff) != 0) {
            b[sumOff] = b[sumOff + 1] = b[sumOff + 2] = b[sumOff + 3] = 0;
            ulong sum = 0;
            for (int i = 0; i + 1 < b.Length; i += 2) {
                sum += BitConverter.ToUInt16(b, i);
                sum = (sum & 0xffff) + (sum >> 16);
            }
            if ((b.Length & 1) != 0) { sum += b[b.Length - 1]; sum = (sum & 0xffff) + (sum >> 16); }
            sum = (sum & 0xffff) + (sum >> 16);
            uint check = (uint)sum + (uint)b.Length;
            BitConverter.GetBytes(check).CopyTo(b, sumOff);
        }
        File.WriteAllBytes(path, b);
        return true;
    }
}
'@

# Копия компилятора Windhawk с LARGEADDRESSAWARE (см. описание скрипта).
# Отметка в копии хранит размер и время файлов bin исходника: если Windhawk
# обновил компилятор без смены версии движка, копия делается заново.
function Get-CompilerStamp([string]$dir) {
    (Get-ChildItem -LiteralPath (Join-Path $dir 'bin') -File | Sort-Object Name |
        ForEach-Object { "$($_.Name)|$($_.Length)|$($_.LastWriteTimeUtc.Ticks)" }) -join "`n"
}

function Get-LaaCompiler {
    $root = Join-Path $CompilerCache $EngineVersion
    $copy = Join-Path $root 'Compiler'
    $stampPath = Join-Path $root 'source-stamp.txt'
    $stamp = Get-CompilerStamp $installedCompiler
    if ((Test-Path -LiteralPath $stampPath) -and ([IO.File]::ReadAllText($stampPath) -eq $stamp)) {
        return $copy
    }

    Write-Host "Готовлю копию компилятора с LARGEADDRESSAWARE: $copy"
    $tmp = "$root.tmp"
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null
    Copy-Item -LiteralPath $installedCompiler -Destination (Join-Path $tmp 'Compiler') -Recurse
    $patched = @()
    foreach ($f in Get-ChildItem -LiteralPath (Join-Path $tmp 'Compiler\bin') -File -Filter *.exe) {
        if ([DevtxtPe]::SetLargeAddressAware($f.FullName)) { $patched += $f.Name }
    }
    if ($patched -notcontains 'clang-20.exe' -and -not (Get-ChildItem -LiteralPath (Join-Path $tmp 'Compiler\bin') -Filter 'clang-*.exe' | Where-Object { $patched -contains $_.Name })) {
        Write-Warning 'Не найден 32-битный clang-*.exe: возможно, компилятор уже 64-битный, флаг не нужен.'
    }
    Write-Host "LARGEADDRESSAWARE: $($patched -join ', ')"
    [IO.File]::WriteAllText((Join-Path $tmp 'source-stamp.txt'), $stamp)
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
    Move-Item -LiteralPath $tmp -Destination $root
    return $copy
}

$compilerPath = if ($UseInstalledCompiler) { $installedCompiler } else { Get-LaaCompiler }
$clang = Join-Path $compilerPath 'bin\clang++.exe'

$bytes = [IO.File]::ReadAllBytes($Source)
$text = [Text.Encoding]::UTF8.GetString($bytes)

function Get-HeaderValue([string]$name) {
    $m = [regex]::Match($text, "(?m)^//\s*@$name\s+(.+?)\s*$")
    if ($m.Success) { return $m.Groups[1].Value }
    return ''
}

if (-not $ModId) { $ModId = Get-HeaderValue 'id' }
if (-not $ModVersion) { $ModVersion = Get-HeaderValue 'version' }
if (-not $ModId -or -not $ModVersion) { throw 'В шапке мода нет @id или @version, укажите -ModId и -ModVersion.' }
$compilerOptions = Get-HeaderValue 'compilerOptions'

# Windhawk делит @compilerOptions по пробелам с учётом кавычек (splitargs).
$extraArgs = @()
if ($compilerOptions) {
    $extraArgs = [regex]::Matches($compilerOptions, '"([^"]*)"|''([^'']*)''|(\S+)') | ForEach-Object {
        if ($_.Groups[1].Success) { $_.Groups[1].Value }
        elseif ($_.Groups[2].Success) { $_.Groups[2].Value }
        else { $_.Groups[3].Value }
    }
}

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$OutDir = (Resolve-Path -LiteralPath $OutDir).Path
$dllPath = Join-Path $OutDir "$($ModId)_$($ModVersion).dll"

$esc = { param($s) $s.Replace('"', '\"') }
$clangArgs = @(
    '-std=c++23', '-O2', '-shared',
    '-DUNICODE', '-D_UNICODE',
    '-DWINVER=0x0A00', '-D_WIN32_WINNT=0x0A00', '-D_WIN32_IE=0x0A00', '-DNTDDI_VERSION=0x0A000008',
    '-D__USE_MINGW_ANSI_STDIO=0',
    '-DWH_MOD',
    ('-DWH_MOD_ID=L"' + (& $esc $ModId) + '"'),
    ('-DWH_MOD_VERSION=L"' + (& $esc $ModVersion) + '"'),
    $engineLib,
    '-x', 'c++', '-',
    '-include', 'windhawk_api.h',
    '-target', $Target,
    '-Wl,--export-all-symbols',
    '-o', $dllPath
) + $extraArgs

# Аргументы для командной строки Windows: кавычки вокруг аргументов с пробелами
# и экранирование внутренних кавычек (правила CommandLineToArgvW).
function Quote-Arg([string]$a) {
    if ($a -notmatch '[\s"]') { return $a }
    $r = ''
    $bs = 0
    foreach ($ch in $a.ToCharArray()) {
        if ($ch -eq '\') { $bs++; continue }
        if ($ch -eq '"') { $r += ('\' * ($bs * 2 + 1)) + '"'; $bs = 0; continue }
        $r += ('\' * $bs) + $ch; $bs = 0
    }
    $r += ('\' * ($bs * 2))
    return '"' + $r + '"'
}

$psi = New-Object Diagnostics.ProcessStartInfo
$psi.FileName = $clang
$psi.Arguments = ($clangArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
$psi.WorkingDirectory = $compilerPath
$psi.UseShellExecute = $false
$psi.RedirectStandardInput = $true
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$psi.StandardErrorEncoding = [Text.Encoding]::UTF8
$psi.StandardOutputEncoding = [Text.Encoding]::UTF8

Write-Host "Мод: $ModId $ModVersion; движок $EngineVersion; $Target"
Write-Host "Флаги мода: $($extraArgs -join ' ')"
Write-Host "Компилятор: $compilerPath"
$sw = [Diagnostics.Stopwatch]::StartNew()
$p = [Diagnostics.Process]::Start($psi)
$stdoutTask = $p.StandardOutput.ReadToEndAsync()
$stderrTask = $p.StandardError.ReadToEndAsync()
$p.StandardInput.BaseStream.Write($bytes, 0, $bytes.Length)
$p.StandardInput.Close()
$p.WaitForExit()
$stdout = $stdoutTask.Result
$stderr = $stderrTask.Result
$sw.Stop()

if ($stdout) { Write-Host $stdout }
if ($stderr) { Write-Host $stderr }
if ($p.ExitCode -ne 0) {
    Write-Host "Сборка не удалась, код $($p.ExitCode)" -ForegroundColor Red
    exit $p.ExitCode
}

$hash = (Get-FileHash -LiteralPath $dllPath -Algorithm SHA256).Hash.ToLowerInvariant()
$hashPath = "$dllPath.sha256"
[IO.File]::WriteAllText($hashPath, "$hash *$([IO.Path]::GetFileName($dllPath))`n", (New-Object Text.UTF8Encoding $false))
$size = (Get-Item -LiteralPath $dllPath).Length
Write-Host ("Готово за {0:n0} с: {1} ({2:n0} байт)" -f $sw.Elapsed.TotalSeconds, $dllPath, $size)
Write-Host "SHA-256: $hash"

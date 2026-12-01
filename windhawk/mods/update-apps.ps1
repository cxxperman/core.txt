<#
.SYNOPSIS
    Переносит свежие исходники модов dark-menus и
    explorer-details-better-file-sizes в части devtxt-apps.wh.cpp: скачивает их
    из ramensoftware/windhawk-mods, оборачивает в namespace части и подставляет
    между маркерами «>>>>> PART …» в devtxt-apps.wh.cpp.

.DESCRIPTION
    Все правки механические и одинаковые при каждом обновлении (полный список —
    в README-apps.md рядом). Если в свежем исходнике не нашлось ожидаемого
    места (оно переписано автором), скрипт останавливается с ошибкой и ничего
    не меняет: такое место надо разобрать вручную.

    Дополнительно скрипт:
      * обновляет строки «Исходные моды» в шапке (версия и коммит);
      * сохраняет раздел настроек исходного мода в upstream-settings\<id>.yaml —
        по git diff видно, изменились ли настройки и надо ли переносить их в
        блок WindhawkModSettings;
      * по желанию сразу собирает мод под обе архитектуры (-Build).

.EXAMPLE
    .\update-apps.ps1                     # обе части, последние версии
    .\update-apps.ps1 -Part darkMenus -Build
    .\update-apps.ps1 -Part fileSizes -Commit c89e4f4b2c154f31a7b6f5f80a164b2f24a288f6
    .\update-apps.ps1 -Part darkMenus -SourceFile D:\dark-menus.wh.cpp
#>
param(
    [ValidateSet('all', 'darkMenus', 'fileSizes')]
    [string]$Part = 'all',
    # Коммит ramensoftware/windhawk-mods. Пусто — последний коммит, менявший файл мода.
    [string]$Commit = '',
    # Локальный исходник вместо скачивания (только вместе с -Part).
    [string]$SourceFile = '',
    [string]$ModFile = (Join-Path $PSScriptRoot 'devtxt-apps.wh.cpp'),
    [string]$WindhawkPath = 'C:\Program Files\Windhawk',
    [switch]$Build,
    # Куда собирать с -Build: в подпапки 32 и 64.
    [string]$OutDir = (Join-Path ([IO.Path]::GetTempPath()) 'windhawk-mod-build\devtxt-apps')
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

$Repo = 'ramensoftware/windhawk-mods'

# Части: id исходного мода, ожидаемые точки входа Windhawk (строка определения
# без «{») и есть ли у мода свой DllMain.
$Parts = [ordered]@{
    darkMenus = @{
        Id      = 'dark-menus'
        Entry   = [ordered]@{
            Init            = 'BOOL Wh_ModInit()'
            Uninit          = 'void Wh_ModUninit()'
            SettingsChanged = 'void Wh_ModSettingsChanged()'
        }
        DllMain = $false
    }
    fileSizes = @{
        Id      = 'explorer-details-better-file-sizes'
        Entry   = [ordered]@{
            Init            = 'BOOL Wh_ModInit()'
            Uninit          = 'void Wh_ModUninit()'
            SettingsChanged = 'BOOL Wh_ModSettingsChanged(BOOL* bReload)'
        }
        DllMain = $true
    }
}

$Utf8NoBom = New-Object Text.UTF8Encoding $false

function Fail([string]$msg) { throw "update-apps: $msg" }

function Read-Lines([string]$path) {
    $text = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)
    return [Collections.Generic.List[string]]($text -replace "`r`n", "`n" -split "`n")
}

function Get-Upstream([string]$modId) {
    $sha = $Commit
    if (-not $sha) {
        $uri = "https://api.github.com/repos/$Repo/commits?path=mods/$modId.wh.cpp&per_page=1"
        $resp = Invoke-RestMethod -Uri $uri -Headers @{ 'User-Agent' = 'devtxt-apps-update' }
        $sha = @($resp)[0].sha
        if (-not $sha) { Fail "не удалось узнать последний коммит $modId" }
    }
    $raw = "https://raw.githubusercontent.com/$Repo/$sha/mods/$modId.wh.cpp"
    $tmp = [IO.Path]::GetTempFileName()
    Invoke-WebRequest -Uri $raw -OutFile $tmp -UseBasicParsing -Headers @{ 'User-Agent' = 'devtxt-apps-update' }
    $lines = Read-Lines $tmp
    Remove-Item $tmp
    return @{ Lines = $lines; Commit = $sha }
}

function Find-Index($lines, [string]$pattern, [int]$start = 0, [switch]$Optional) {
    for ($i = $start; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match $pattern) { return $i }
    }
    if ($Optional) { return -1 }
    Fail "не найдено место по шаблону: $pattern"
}

function Get-Header($lines, [string]$name) {
    foreach ($l in $lines) {
        if ($l -match "^//\s*@$name\s+(.+?)\s*$") { return $Matches[1] }
        if ($l -match '^// ==/WindhawkMod==') { break }
    }
    return ''
}

function Get-HeaderAll($lines, [string]$name) {
    $r = @()
    foreach ($l in $lines) {
        if ($l -match "^//\s*@$name\s+(.+?)\s*$") { $r += $Matches[1] }
        if ($l -match '^// ==/WindhawkMod==') { break }
    }
    return $r
}

function Get-SettingsSnapshot($lines) {
    $s = Find-Index $lines '^// ==WindhawkModSettings=='
    $e = Find-Index $lines '^// ==/WindhawkModSettings==' $s
    return [Collections.Generic.List[string]]$lines.GetRange($s, $e - $s + 1)
}

# Механические правки одного исходника. Возвращает текст части и сведения о ней.
function Convert-Part([string]$partName, $info, $src) {
    $lines = [Collections.Generic.List[string]]$src.Lines
    $modId = Get-Header $lines 'id'
    $version = Get-Header $lines 'version'
    if ($modId -ne $info.Id) { Fail "ожидался @id $($info.Id), в исходнике $modId" }
    $settings = Get-SettingsSnapshot $lines
    $header = @{
        Include         = @(Get-HeaderAll $lines 'include')
        Exclude         = @(Get-HeaderAll $lines 'exclude')
        Architecture    = @(Get-HeaderAll $lines 'architecture')
        CompilerOptions = Get-Header $lines 'compilerOptions'
    }

    # 1. Шапка, описание и настройки остаются в исходном моде: у нас свой блок.
    $e = Find-Index $lines '^// ==/WindhawkModSettings=='
    $lines.RemoveRange(0, $e + 1)

    # 2. Явные специализации шаблонов и extern "C"-блоки внутри namespace части
    #    не работают — их надо переносить в общий пролог вручную.
    if ((Find-Index $lines '^\s*template\s*<>' -Optional) -ge 0) {
        Fail 'в исходнике есть явная специализация шаблона — её нельзя оставить внутри namespace части'
    }
    if ((Find-Index $lines '^\s*extern\s+"C"\s*\{' -Optional) -ge 0) {
        Fail 'в исходнике есть блок extern "C" { … } — разберите его вручную'
    }

    # 3. Препроцессор: подключения заголовков — в общем прологе.
    $includes = @()
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $l = $lines[$i]
        if ($l -match '^\s*#\s*include\s*([<"].+?[>"])') {
            $includes += $Matches[1]
            $lines[$i] = '// [devtxt] ' + $l
        }
    }

    # 4. Экспортов у части быть не должно: точки входа dll — в диспетчере.
    if ((Find-Index $lines '__declspec\(dllexport\)|\bSTDAPI\s+Dll\w+\(' -Optional) -ge 0) {
        Fail 'в исходнике появился экспорт dll (__declspec(dllexport) / STDAPI Dll…) — доработайте диспетчер'
    }

    # 5. DllMain -> PartDllMain, его вызывает общий DllMain диспетчера.
    $dllMainHits = 0
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match '\bDllMain\s*\(') {
            if ($lines[$i] -notmatch '^BOOL WINAPI DllMain\(HINSTANCE hinstDLL, DWORD fdwReason, LPVOID lpReserved\) \{$') {
                Fail "DllMain в неожиданном виде: $($lines[$i].Trim())"
            }
            $lines[$i] = $lines[$i] -replace '\bDllMain\(', 'PartDllMain('
            $dllMainHits++
        }
    }
    $expectedDllMain = if ($info.DllMain) { 1 } else { 0 }
    if ($dllMainHits -ne $expectedDllMain) {
        Fail "ожидалось определений DllMain: $expectedDllMain, найдено $dllMainHits. Поправьте диспетчер в devtxt-apps.wh.cpp."
    }

    # 6. Точки входа Windhawk -> функции части, их вызывает диспетчер.
    $entry = [ordered]@{}
    for ($i = 0; $i -lt $lines.Count; $i++) {
        # Определение: с начала строки, без «;» (не объявление и не вызов).
        if ($lines[$i] -match '^\w[\w\s\*]*\bWh_Mod(\w+)\([^;]*$') {
            $entry[$Matches[1]] = ($lines[$i] -replace '\s*\{\s*$', '').Trim()
        }
        $lines[$i] = [regex]::Replace($lines[$i], '\bWh_Mod(Init|AfterInit|BeforeUninit|Uninit|SettingsChanged)\b', 'PartMod$1')
    }
    $expected = @($info.Entry.Keys)
    $names = @($entry.Keys)
    if (Compare-Object ($names | Sort-Object) ($expected | Sort-Object)) {
        Fail "набор точек входа изменился: $($names -join ', ') (ожидалось $($expected -join ', ')). Поправьте диспетчер в devtxt-apps.wh.cpp."
    }
    foreach ($k in $expected) {
        if ($entry[$k] -ne $info.Entry[$k]) {
            Fail "сигнатура изменилась: '$($entry[$k])' вместо '$($info.Entry[$k])'. Поправьте диспетчер."
        }
    }

    $body = ($lines -join "`n").TrimEnd()
    if ($body -match '(?m)^\s*#\s*include') { Fail 'остались #include' }

    return @{
        Body = $body; Includes = $includes; Header = $header
        ModId = $modId; Version = $version; Settings = $settings
    }
}

function Get-PartPrologue([string]$partName) {
    $ns = "part_$partName"
    return @"
namespace $ns {

// [devtxt] Обёртки API Windhawk для части: имена настроек и значений получают
// префикс "$partName.", хуки идут через общий реестр (см. devtxt::SetFunctionHook).
inline int Wh_GetIntSetting(PCWSTR valueName, ...) {
    va_list args;
    va_start(args, valueName);
    int result = devtxt::GetIntSettingV(L"$partName.", valueName, args);
    va_end(args);
    return result;
}

inline PCWSTR Wh_GetStringSetting(PCWSTR valueName, ...) {
    va_list args;
    va_start(args, valueName);
    PCWSTR result = devtxt::GetStringSettingV(L"$partName.", valueName, args);
    va_end(args);
    return result;
}

inline int Wh_GetIntValue(PCWSTR valueName, int defaultValue) {
    return ::Wh_GetIntValue(devtxt::Prefixed(L"$partName.", valueName).c_str(), defaultValue);
}

inline BOOL Wh_SetIntValue(PCWSTR valueName, int value) {
    return ::Wh_SetIntValue(devtxt::Prefixed(L"$partName.", valueName).c_str(), value);
}

inline size_t Wh_GetStringValue(PCWSTR valueName, PWSTR stringBuffer, size_t bufferChars) {
    return ::Wh_GetStringValue(devtxt::Prefixed(L"$partName.", valueName).c_str(), stringBuffer, bufferChars);
}

inline BOOL Wh_SetStringValue(PCWSTR valueName, PCWSTR value) {
    return ::Wh_SetStringValue(devtxt::Prefixed(L"$partName.", valueName).c_str(), value);
}

inline BOOL Wh_DeleteValue(PCWSTR valueName) {
    return ::Wh_DeleteValue(devtxt::Prefixed(L"$partName.", valueName).c_str());
}

inline BOOL Wh_SetFunctionHook(void* targetFunction, void* hookFunction, void** originalFunction) {
    return devtxt::SetFunctionHook(L"$partName", targetFunction, hookFunction, originalFunction);
}

inline BOOL Wh_ApplyHookOperations() {
    return devtxt::ApplyHookOperations();
}

namespace WindhawkUtils {
using namespace ::WindhawkUtils;

template <typename Prototype>
BOOL SetFunctionHook(Prototype* targetFunction, Prototype* hookFunction, Prototype** originalFunction) {
    return devtxt::SetFunctionHook(L"$partName", reinterpret_cast<void*>(targetFunction),
                                   reinterpret_cast<void*>(hookFunction),
                                   reinterpret_cast<void**>(originalFunction));
}

template <typename Prototype>
BOOL SetFunctionHook(Prototype* targetFunction, Prototype* hookFunction, std::nullptr_t) {
    return devtxt::SetFunctionHook(L"$partName", reinterpret_cast<void*>(targetFunction),
                                   reinterpret_cast<void*>(hookFunction), nullptr);
}
}  // namespace WindhawkUtils

// [devtxt] Ниже — исходник мода почти дословно.

"@
}

function Set-Region([string]$text, [string]$begin, [string]$end, [string]$content, [string]$beginLine) {
    $bi = $text.IndexOf($begin, [StringComparison]::Ordinal)
    $ei = $text.IndexOf($end, [StringComparison]::Ordinal)
    if ($bi -lt 0 -or $ei -lt 0 -or $ei -lt $bi) { Fail "в $ModFile нет маркеров '$begin' … '$end'" }
    $lineStart = $text.LastIndexOf("`n", $bi, [StringComparison]::Ordinal) + 1
    if (-not $beginLine) {
        $lineEnd = $text.IndexOf("`n", $bi, [StringComparison]::Ordinal)
        $beginLine = $text.Substring($lineStart, $lineEnd - $lineStart)
    }
    return $text.Substring(0, $lineStart) + $beginLine + "`n" + $content + "`n" + $text.Substring($ei)
}

# Имена dll из таблицы импорта PE (32 и 64 бита).
function Get-ImportDlls([string]$path) {
    $b = [IO.File]::ReadAllBytes($path)
    $pe = [BitConverter]::ToUInt32($b, 0x3c)
    $nsec = [BitConverter]::ToUInt16($b, $pe + 6)
    $opt = $pe + 24
    $secOff = $opt + [BitConverter]::ToUInt16($b, $pe + 20)
    $is64 = [BitConverter]::ToUInt16($b, $opt) -eq 0x20b
    $dd = $opt + $(if ($is64) { 112 } else { 96 })
    $toOff = {
        param([uint32]$rva)
        for ($i = 0; $i -lt $nsec; $i++) {
            $s = $secOff + $i * 40
            $va = [BitConverter]::ToUInt32($b, $s + 12)
            $size = [Math]::Max([BitConverter]::ToUInt32($b, $s + 8), [BitConverter]::ToUInt32($b, $s + 16))
            if ($rva -ge $va -and $rva -lt $va + $size) { return $rva - $va + [BitConverter]::ToUInt32($b, $s + 20) }
        }
        return -1
    }
    $names = @()
    $imp = [BitConverter]::ToUInt32($b, $dd + 8)
    if ($imp) {
        for ($d = (& $toOff $imp); ; $d += 20) {
            $nameRva = [BitConverter]::ToUInt32($b, $d + 12)
            if (-not $nameRva) { break }
            $o = & $toOff $nameRva
            $e = [Array]::IndexOf($b, [byte]0, [int]$o)
            $names += [Text.Encoding]::ASCII.GetString($b, $o, $e - $o)
        }
    }
    return $names
}

# Статический импорт, который есть и грузится во всех программах (см.
# README-apps.md, «Импорт dll»). windhawk.dll и *.whl подставляет сам Windhawk.
function Test-AllowedImport([string]$dll) {
    $allowed = @('windhawk.dll', 'kernel32.dll', 'user32.dll', 'gdi32.dll', 'advapi32.dll', 'ntdll.dll',
        'ole32.dll', 'oleaut32.dll', 'shlwapi.dll', 'uxtheme.dll', 'propsys.dll', 'msvcrt.dll')
    $d = $dll.ToLowerInvariant()
    return ($allowed -contains $d) -or $d.EndsWith('.whl')
}

# ---------------------------------------------------------------------------

if ($SourceFile -and $Part -eq 'all') { Fail '-SourceFile можно указать только вместе с -Part' }
if (-not (Test-Path -LiteralPath $ModFile)) { Fail "нет файла $ModFile" }

$text = [IO.File]::ReadAllText($ModFile, [Text.Encoding]::UTF8) -replace "`r`n", "`n"
$settingsDir = Join-Path $PSScriptRoot 'upstream-settings'
New-Item -ItemType Directory -Force -Path $settingsDir | Out-Null

$ourHeader = $text.Substring(0, $text.IndexOf('// ==/WindhawkMod==', [StringComparison]::Ordinal))
$ourExclude = @([regex]::Matches($ourHeader, '(?m)^//\s*@exclude\s+(.+?)\s*$') | ForEach-Object { $_.Groups[1].Value })
$ourArch = @([regex]::Matches($ourHeader, '(?m)^//\s*@architecture\s+(.+?)\s*$') | ForEach-Object { $_.Groups[1].Value })
$ourOptions = ([regex]::Match($ourHeader, '(?m)^//\s*@compilerOptions\s+(.+?)\s*$')).Groups[1].Value -split '\s+'

$selected = if ($Part -eq 'all') { @($Parts.Keys) } else { @($Part) }
$allIncludes = @()
$notes = @()
foreach ($p in $selected) {
    $info = $Parts[$p]
    Write-Host "== $p ($($info.Id))"
    if ($SourceFile) {
        $src = @{ Lines = (Read-Lines (Resolve-Path -LiteralPath $SourceFile).Path); Commit = $(if ($Commit) { $Commit } else { 'local' }) }
    } else {
        $src = Get-Upstream $info.Id
    }
    $r = Convert-Part $p $info $src
    Write-Host "   версия $($r.Version), коммит $($src.Commit)"

    $content = (Get-PartPrologue $p) + $r.Body + "`n`n}  // namespace part_$p"
    $beginLine = "// >>>>> PART $p BEGIN | $($r.ModId) $($r.Version) | $Repo@$($src.Commit) | сгенерировано update-apps.ps1, вручную не править"
    $text = Set-Region $text ">>>>> PART $p BEGIN" "// <<<<< PART $p END" $content $beginLine

    # Строка «Исходные моды» в шапке.
    $lineRegex = "(?m)^//   - $([regex]::Escape($r.ModId)) .*$"
    if ($text -notmatch $lineRegex) { Fail "в шапке нет строки '//   - $($r.ModId) …'" }
    $text = [regex]::Replace($text, $lineRegex, "//   - $($r.ModId) $($r.Version), $Repo@$($src.Commit)")

    # Шапка исходного мода: то, что надо сверить с нашей вручную.
    if ((@($r.Header.Include) -join '|') -ne '*') {
        $notes += "${p}: @include исходного мода теперь '$(@($r.Header.Include) -join ', ')' (у нас '*') — проверьте выбор частей в диспетчере."
    }
    $newExcl = @($r.Header.Exclude | Where-Object { $ourExclude -notcontains $_ })
    if ($newExcl.Count) {
        $notes += "${p}: в @exclude исходного мода есть то, чего нет у нас: $($newExcl -join ', ')."
    }
    $missingArch = @($r.Header.Architecture | Where-Object { $ourArch -notcontains $_ })
    if (@($r.Header.Architecture).Count -and $missingArch.Count) {
        $notes += "${p}: @architecture исходного мода: $(@($r.Header.Architecture) -join ', ')."
    }
    $newOpts = @(($r.Header.CompilerOptions -split '\s+') | Where-Object { $_ -and ($ourOptions -notcontains $_.ToLowerInvariant()) -and ($ourOptions -notcontains $_) })
    if ($newOpts.Count) {
        $notes += "${p}: в @compilerOptions исходного мода есть $($newOpts -join ' ') — новая библиотека? Проверьте импорт dll (README-apps.md, «Импорт dll»)."
    }

    $snapPath = Join-Path $settingsDir "$($r.ModId).yaml"
    $newSnap = ($r.Settings -join "`n") + "`n"
    $oldSnap = if (Test-Path -LiteralPath $snapPath) { [IO.File]::ReadAllText($snapPath) -replace "`r`n", "`n" } else { '' }
    if ($oldSnap -ne $newSnap) {
        [IO.File]::WriteAllText($snapPath, $newSnap, $Utf8NoBom)
        if ($oldSnap) {
            $notes += "Настройки $($r.ModId) изменились: см. git diff $snapPath и перенесите изменения в блок WindhawkModSettings (раздел '$p')."
        }
    }

    $allIncludes += $r.Includes
}

# Заголовки, которых нет в прологе, — в блок дополнительных подключений.
$prologIncludes = [regex]::Matches($text.Substring(0, $text.IndexOf('>>>>> PART ', [StringComparison]::Ordinal)), '(?m)^#include\s*([<"].+?[>"])') | ForEach-Object { $_.Groups[1].Value }
$missing = @($allIncludes | Sort-Object -Unique | Where-Object { $prologIncludes -notcontains $_ })
if ($missing.Count) {
    $notes += "Новые заголовки в исходниках: $($missing -join ', '). Они добавлены в блок EXTRA INCLUDES; проверьте сборкой, что порядок подходит."
    $extraBegin = '// >>>>> EXTRA INCLUDES BEGIN'
    $bi = $text.IndexOf($extraBegin, [StringComparison]::Ordinal); $ei = $text.IndexOf('// <<<<< EXTRA INCLUDES END', [StringComparison]::Ordinal)
    $current = $text.Substring($text.IndexOf("`n", $bi, [StringComparison]::Ordinal) + 1, $ei - $text.IndexOf("`n", $bi, [StringComparison]::Ordinal) - 1).TrimEnd()
    $add = ($missing | ForEach-Object { "#include $_" }) -join "`n"
    $text = Set-Region $text $extraBegin '// <<<<< EXTRA INCLUDES END' (($current, $add | Where-Object { $_ }) -join "`n") $null
}

[IO.File]::WriteAllText($ModFile, $text, $Utf8NoBom)
Write-Host "Записано: $ModFile"
foreach ($n in $notes) { Write-Warning $n }

if ($Build) {
    $buildScript = Join-Path $PSScriptRoot 'build-mod.ps1'
    $outRoot = $OutDir
    $modId = ([regex]::Match($text, '(?m)^//\s*@id\s+(\S+)')).Groups[1].Value
    $modVersion = ([regex]::Match($text, '(?m)^//\s*@version\s+(\S+)')).Groups[1].Value
    foreach ($t in @(@{ Target = 'i686-w64-mingw32'; Dir = '32' }, @{ Target = 'x86_64-w64-mingw32'; Dir = '64' })) {
        $outDir = Join-Path $outRoot $t.Dir
        $global:LASTEXITCODE = 0
        & $buildScript $ModFile -WindhawkPath $WindhawkPath -Target $t.Target -OutDir $outDir
        if ($global:LASTEXITCODE) { exit $global:LASTEXITCODE }
        $dll = Join-Path $outDir "$($modId)_$($modVersion).dll"
        $bad = @(Get-ImportDlls $dll | Where-Object { -not (Test-AllowedImport $_) })
        if ($bad.Count) {
            Write-Warning "$($t.Dir)-битная dll статически импортирует $($bad -join ', ') — этих dll может не быть или их не стоит грузить в каждую программу. Перенесите функции в блок DYNAMIC IMPORTS (README-apps.md, «Импорт dll»)."
        } else {
            Write-Host "Импорт $($t.Dir)-битной dll: только разрешённые dll."
        }
    }
}

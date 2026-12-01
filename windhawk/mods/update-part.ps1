<#
.SYNOPSIS
    Переносит свежий исходник мода m417z в соответствующую часть
    devtxt-style.wh.cpp: скачивает его из ramensoftware/windhawk-mods, вырезает
    встроенные темы и таймер статистики, оборачивает в namespace части и
    подставляет между маркерами «>>>>> PART …» в devtxt-style.wh.cpp.

.DESCRIPTION
    Все правки механические и одинаковые при каждом обновлении (полный список —
    в README.md рядом). Если в свежем исходнике не нашлось ожидаемого места
    (оно переписано автором), скрипт останавливается с ошибкой и ничего не
    меняет: такое место надо разобрать вручную.

    Дополнительно скрипт:
      * перегенерирует блок WinUI 2 по заголовкам компилятора Windhawk;
      * обновляет строки «Исходные моды» в шапке (версия и коммит);
      * сохраняет раздел настроек исходного мода (без списка тем) в
        upstream-settings\<id>.yaml — по git diff видно, изменились ли
        настройки и надо ли переносить их в блок WindhawkModSettings;
      * по желанию сразу собирает мод (-Build).

.EXAMPLE
    .\update-part.ps1                     # все части, последние версии
    .\update-part.ps1 -Part taskbar -Build
    .\update-part.ps1 -Part explorer -Commit 12b5a5cebac0d359e06df2efdb1aa0c4014c86a2
    .\update-part.ps1 -Part taskbar -SourceFile D:\windows-11-taskbar-styler.wh.cpp
#>
param(
    [ValidateSet('all', 'taskbar', 'startMenu', 'notifications', 'explorer', 'settings', 'volume', 'iconSize',
                 'autoHideMaximized', 'autoHideSpeed', 'trayIcons', 'classicMenu', 'middleClick', 'volumePerApp')]
    [string]$Part = 'all',
    # Коммит ramensoftware/windhawk-mods. Пусто — последний коммит, менявший файл мода.
    [string]$Commit = '',
    # Локальный исходник вместо скачивания (только вместе с -Part).
    [string]$SourceFile = '',
    [string]$ModFile = (Join-Path $PSScriptRoot 'devtxt-style.wh.cpp'),
    [string]$WindhawkPath = 'C:\Program Files\Windhawk',
    [switch]$Build
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

$Repo = 'ramensoftware/windhawk-mods'

# Точки входа исходных модов. Диспетчер в devtxt-style.wh.cpp написан под эти
# наборы и сигнатуры: если в новой версии они другие, скрипт остановится.
$EInit = 'BOOL Wh_ModInit() {'
$EAfterInit = 'void Wh_ModAfterInit() {'
$EBeforeUninit = 'void Wh_ModBeforeUninit() {'
$EUninit = 'void Wh_ModUninit() {'
$ESettingsChanged = 'void Wh_ModSettingsChanged() {'
$ESettingsChangedEx = 'BOOL Wh_ModSettingsChanged(BOOL* bReload) {'
$StylerEntry = @{ Init = $EInit; AfterInit = $EAfterInit; Uninit = $EUninit; SettingsChanged = $ESettingsChanged }

# Части (ключ — имя части и префикс её настроек):
#   Id    — id исходного мода в ramensoftware/windhawk-mods;
#   Kind  — styler (семья стайлеров m417z: темы, статистика, TAP) или plain
#           (обычный мод, только механика namespace);
#   Clsid — свой CLSID для TAP стайлера (менять нельзя: он отличает нашу dll от
#           исходных модов, у которых общий CLSID_WindhawkTAP);
#   Exe   — процессы части; должны совпадать с @include исходного мода и с
#           диспетчером в devtxt-style.wh.cpp (иначе скрипт остановится);
#   Entry — точки входа исходного мода и их сигнатуры.
$Parts = [ordered]@{
    taskbar           = @{ Id = 'windows-11-taskbar-styler';             Kind = 'styler'; Clsid = '5e4526a3-29a7-4aac-9bc5-2fa644e6c981'; Exe = @('explorer.exe'); Entry = $StylerEntry }
    startMenu         = @{ Id = 'windows-11-start-menu-styler';          Kind = 'styler'; Clsid = 'b3b25707-b4ab-4dbb-b58b-840fb7c2e69d'; Exe = @('StartMenuExperienceHost.exe', 'SearchHost.exe', 'SearchApp.exe'); Entry = $StylerEntry }
    notifications     = @{ Id = 'windows-11-notification-center-styler'; Kind = 'styler'; Clsid = '640dd82f-7b7c-4d42-9eba-8b66d0037a39'; Exe = @('ShellExperienceHost.exe', 'ShellHost.exe'); Entry = $StylerEntry }
    explorer          = @{ Id = 'windows-11-file-explorer-styler';       Kind = 'styler'; Clsid = '9f9768e8-1012-4f4e-be47-3a7e491e797d'; Exe = @('explorer.exe'); Entry = $StylerEntry }
    settings          = @{ Id = 'windows-11-settings-styler';            Kind = 'styler'; Clsid = '1f621d10-363a-43df-955f-5531cb346f4d'; Exe = @('SystemSettings.exe'); Entry = $StylerEntry }
    volume            = @{ Id = 'taskbar-volume-control';                Kind = 'plain'; Exe = @('explorer.exe', 'ShellExperienceHost.exe', 'SndVol.exe')
                           Entry = @{ Init = $EInit; AfterInit = $EAfterInit; Uninit = $EUninit; SettingsChanged = $ESettingsChangedEx } }
    iconSize          = @{ Id = 'taskbar-icon-size';                     Kind = 'plain'; Exe = @('explorer.exe')
                           Entry = @{ Init = $EInit; AfterInit = $EAfterInit; BeforeUninit = $EBeforeUninit; Uninit = $EUninit; SettingsChanged = $ESettingsChanged } }
    autoHideMaximized = @{ Id = 'taskbar-auto-hide-when-maximized';      Kind = 'plain'; Exe = @('explorer.exe')
                           Entry = @{ Init = $EInit; AfterInit = $EAfterInit; Uninit = $EUninit; SettingsChanged = $ESettingsChangedEx } }
    autoHideSpeed     = @{ Id = 'taskbar-auto-hide-speed';               Kind = 'plain'; Exe = @('explorer.exe')
                           Entry = @{ Init = $EInit; AfterInit = $EAfterInit; Uninit = $EUninit; SettingsChanged = $ESettingsChangedEx } }
    trayIcons         = @{ Id = 'taskbar-tray-system-icon-tweaks';       Kind = 'plain'; Exe = @('explorer.exe')
                           Entry = @{ Init = $EInit; AfterInit = $EAfterInit; BeforeUninit = $EBeforeUninit; Uninit = $EUninit; SettingsChanged = $ESettingsChanged } }
    classicMenu       = @{ Id = 'explorer-context-menu-classic';         Kind = 'plain'; Exe = @('explorer.exe')
                           Entry = @{ Init = $EInit; Uninit = $EUninit; SettingsChanged = $ESettingsChanged } }
    middleClick       = @{ Id = 'taskbar-button-click';                  Kind = 'plain'; Exe = @('explorer.exe')
                           Entry = @{ Init = $EInit; AfterInit = $EAfterInit; Uninit = $EUninit; SettingsChanged = $ESettingsChangedEx } }
    volumePerApp      = @{ Id = 'taskbar-volume-control-per-app';        Kind = 'plain'; Exe = @('explorer.exe')
                           Entry = @{ Init = $EInit; AfterInit = $EAfterInit; Uninit = $EUninit; SettingsChanged = $ESettingsChanged } }
}

$Utf8NoBom = New-Object Text.UTF8Encoding $false

function Fail([string]$msg) { throw "update-part: $msg" }

function Read-Lines([string]$path) {
    $text = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)
    return [Collections.Generic.List[string]]($text -replace "`r`n", "`n" -split "`n")
}

function Get-Upstream([string]$modId) {
    $sha = $Commit
    if (-not $sha) {
        $uri = "https://api.github.com/repos/$Repo/commits?path=mods/$modId.wh.cpp&per_page=1"
        $resp = Invoke-RestMethod -Uri $uri -Headers @{ 'User-Agent' = 'devtxt-style-update' }
        $sha = @($resp)[0].sha
        if (-not $sha) { Fail "не удалось узнать последний коммит $modId" }
    }
    $raw = "https://raw.githubusercontent.com/$Repo/$sha/mods/$modId.wh.cpp"
    $tmp = [IO.Path]::GetTempFileName()
    Invoke-WebRequest -Uri $raw -OutFile $tmp -UseBasicParsing -Headers @{ 'User-Agent' = 'devtxt-style-update' }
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

# Конец блока { … }, начинающегося в строке $start: счёт скобок без строк,
# символьных литералов и комментариев //.
function Find-BlockEnd($lines, [int]$start) {
    $depth = 0
    $seen = $false
    for ($i = $start; $i -lt $lines.Count; $i++) {
        $l = $lines[$i] -replace '//.*$', ''
        $l = $l -replace 'L?R"\(.*?\)"', '' -replace 'L?"(\\.|[^"\\])*"', '' -replace "L?'(\\.|[^'\\])*'", ''
        foreach ($ch in $l.ToCharArray()) {
            if ($ch -eq '{') { $depth++; $seen = $true }
            elseif ($ch -eq '}') { $depth-- }
        }
        if ($seen -and $depth -eq 0) { return $i }
    }
    Fail "не найден конец блока, начатого в строке $($start + 1)"
}

function Replace-Range($lines, [int]$from, [int]$to, [string[]]$with) {
    $lines.RemoveRange($from, $to - $from + 1)
    $lines.InsertRange($from, [string[]]$with)
}

function Get-Header($lines, [string]$name) {
    foreach ($l in $lines) {
        if ($l -match "^//\s*@$name\s+(.+?)\s*$") { return $Matches[1] }
        if ($l -match '^// ==/WindhawkMod==') { break }
    }
    return ''
}

function Get-SettingsSnapshot($lines) {
    $s = Find-Index $lines '^// ==WindhawkModSettings=='
    $e = Find-Index $lines '^// ==/WindhawkModSettings==' $s
    $block = [Collections.Generic.List[string]]$lines.GetRange($s, $e - $s + 1)
    # Список тем меняется почти в каждой версии и нам не нужен.
    $t = Find-Index $block '^- theme:' -Optional
    if ($t -ge 0) {
        $n = Find-Index $block '^(- |\*/)' ($t + 1)
        $block.RemoveRange($t, $n - $t)
    }
    return $block
}

function ConvertTo-ClsidInitializer([string]$guid) {
    $g = [guid]$guid
    $b = $g.ToByteArray()
    $d1 = [BitConverter]::ToUInt32($b, 0); $d2 = [BitConverter]::ToUInt16($b, 4); $d3 = [BitConverter]::ToUInt16($b, 6)
    $tail = ($b[8..15] | ForEach-Object { '0x{0:x2}' -f $_ }) -join ', '
    return ('{{ 0x{0:x8}, 0x{1:x4}, 0x{2:x4}, {{ {3} }} }}' -f $d1, $d2, $d3, $tail)
}

# Механические правки одного исходника. Возвращает текст части и сведения о ней.
function Convert-Part([string]$partName, $info, $src) {
    $lines = [Collections.Generic.List[string]]$src.Lines
    $modId = Get-Header $lines 'id'
    $version = Get-Header $lines 'version'
    if ($modId -ne $info.Id) { Fail "ожидался @id $($info.Id), в исходнике $modId" }
    $settings = Get-SettingsSnapshot $lines
    $isStyler = $info.Kind -eq 'styler'

    # 0. Процессы и библиотеки: диспетчер и @compilerOptions мода написаны под них.
    $srcExe = @()
    $srcLibs = @()
    foreach ($l in $lines) {
        if ($l -match '^//\s*@include\s+(\S+)') { $srcExe += $Matches[1] }
        if ($l -match '^//\s*@compilerOptions\s+(.+?)\s*$') { $srcLibs += @([regex]::Matches($Matches[1], '-l\S+') | ForEach-Object { $_.Value }) }
        if ($l -match '^// ==/WindhawkMod==') { break }
    }
    if (Compare-Object @($srcExe | Sort-Object) @($info.Exe | Sort-Object)) {
        Fail "процессы $modId изменились: $($srcExe -join ', ') (ожидалось $($info.Exe -join ', ')). Поправьте `$Parts, @include и диспетчер в devtxt-style.wh.cpp."
    }
    $missingLibs = @($srcLibs | Where-Object { $ModCompilerOptions -notcontains $_ })
    if ($missingLibs.Count) {
        Fail "$modId требует библиотек, которых нет в @compilerOptions мода: $($missingLibs -join ' '). Добавьте их и проверьте импорт dll (README, «Импорт dll»)."
    }

    # 1. Шапка, описание и настройки остаются в исходном моде: у нас свой блок.
    $e = Find-Index $lines '^// ==/WindhawkModSettings=='
    $lines.RemoveRange(0, $e + 1)

    if (-not $isStyler) {
        foreach ($p in @('^const Theme ', '\bDllGetClassObject\b', '^PTP_TIMER g_statsTimer;', '^\s*template\s*<>')) {
            if ((Find-Index $lines $p -Optional) -ge 0) { Fail "в обычной части $modId найдено '$p' — её надо разбирать как стайлер или доработать скрипт" }
        }
    }

    $abiBlock = $null
    $isWinUI2 = $false
    if ($isStyler) {
    # 2. Встроенные темы.
    $firstTheme = Find-Index $lines '^const Theme '
    $s = $firstTheme
    while ($s -ge 0 -and $lines[$s] -notmatch '^// clang-format off') { $s-- }
    if ($s -lt 0) { Fail 'не найден "// clang-format off" перед таблицами тем' }
    $e = Find-Index $lines '^// clang-format on' $firstTheme
    $themeNames = @()
    for ($i = $s; $i -le $e; $i++) {
        if ($lines[$i] -match '^const Theme (\w+)') { $themeNames += $Matches[1] }
    }
    Replace-Range $lines $s $e @('// [devtxt] Встроенные темы исходного мода вырезаны (update-part.ps1).')
    if ((Find-Index $lines '^const Theme ' -Optional) -ge 0) { Fail 'таблицы тем есть и вне ожидаемого блока' }
    if (-not $themeNames) { Fail 'в блоке тем не найдено ни одной таблицы const Theme' }
    $themeRegex = '&(' + (($themeNames | ForEach-Object { [regex]::Escape($_) }) -join '|') + ')\b'
    $bareRegex = '\b(' + (($themeNames | ForEach-Object { [regex]::Escape($_) }) -join '|') + ')\b'
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match $themeRegex) {
            $lines[$i] = [regex]::Replace($lines[$i], $themeRegex, 'static_cast<const Theme*>(nullptr)')
        }
        if ($lines[$i] -match $bareRegex) { Fail "тема упоминается не через &: $($lines[$i].Trim())" }
    }

    # 3. Таймер статистики (отправлял выбранную тему на github.com) — заглушки.
    $s = Find-Index $lines '^PTP_TIMER g_statsTimer;'
    $stop = Find-Index $lines '^void StopStatsTimer\(\) \{' $s
    $e = Find-BlockEnd $lines $stop
    Replace-Range $lines $s $e @(
        '// [devtxt] Таймер статистики исходного мода вырезан (update-part.ps1).',
        'bool StartStatsTimer() { return false; }',
        'void StopStatsTimer() {}')

    # 4. Опережающее объявление namespace winrt — в общем прологе.
    $s = Find-Index $lines '^// forward declare namespaces we alias'
    $e = Find-Index $lines '^\}\s*$' $s
    Replace-Range $lines $s $e @('// [devtxt] Объявление namespace winrt перенесено в общий пролог.')

    # 5. Объявления ABI для эффектов и специализации guid_v — в общем прологе.
    $s = Find-Index $lines '^// windows\.graphics\.effects\.interop\.h'
    $g = Find-Index $lines '^template <> inline constexpr winrt::guid winrt::impl::guid_v<ABI::Windows::Graphics::Effects::IGraphicsEffectD2D1Interop>' $s
    $e = Find-Index $lines '^\};' $g
    $abiBlock = $lines.GetRange($s, $e - $s + 1) -join "`n"
    Replace-Range $lines $s $e @('// [devtxt] windows.graphics.effects.interop.h перенесён в общий пролог.')
    $s = Find-Index $lines '^template <> inline constexpr winrt::guid winrt::impl::guid_v<winrt::impl::abi_t<winrt::Windows::Foundation::IPropertyValue>>'
    $e = Find-Index $lines '^\};' $s
    Replace-Range $lines $s $e @('// [devtxt] guid_v<abi_t<IPropertyValue>> перенесён в общий пролог.')
    if ((Find-Index $lines '^\s*template\s*<>' -Optional) -ge 0) {
        Fail 'осталась явная специализация шаблона — её нельзя оставить внутри namespace части'
    }
    }  # styler

    # 6. Препроцессор: подключения заголовков — в общем прологе.
    $includes = @()
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $l = $lines[$i]
        if ($l -match '^\s*#\s*include\s*([<"].+?[>"])') {
            $includes += $Matches[1]
            $lines[$i] = '// [devtxt] ' + $l
        } elseif ($l -match '^\s*#\s*undef\s+GetCurrentTime\b') {
            $lines[$i] = '// [devtxt] ' + $l
        } elseif ($l -match '^\s*#\s*define\s+WH_WINRT_WINUI2\b') {
            $isWinUI2 = $true
            $lines[$i] = '// [devtxt] ' + $l
        }
    }

    if ($isStyler) {
    # 7. Экспорт COM-фабрики: у мода одна, она в диспетчере.
    $hits = 0
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $l = $lines[$i]
        if ($l -match '^__declspec\(dllexport\)\s*$') { $lines[$i] = '// [devtxt] ' + $l; $hits++ }
        elseif ($l -match '\bSTDAPI DllGetClassObject\(') { $lines[$i] = $l -replace '\bSTDAPI DllGetClassObject\(', 'HRESULT PartDllGetClassObject('; $hits++ }
        elseif ($l -match '\bSTDAPI DllCanUnloadNow\(') { $lines[$i] = $l -replace '\bSTDAPI DllCanUnloadNow\(', 'HRESULT PartDllCanUnloadNow('; $hits++ }
    }
    if ($hits -ne 4) { Fail "ожидалось 4 правки экспорта DllGetClassObject/DllCanUnloadNow, сделано $hits" }

    # 8. Свой CLSID для TAP.
    $i = Find-Index $lines '^static constexpr CLSID CLSID_WindhawkTAP = '
    $lines[$i] = 'static constexpr CLSID CLSID_WindhawkTAP = ' + (ConvertTo-ClsidInitializer $info.Clsid) + ';  // [devtxt] свой CLSID части'

    # 8a. Прежнее значение свойства, которое стайлер запоминает, чтобы вернуть
    #     при выгрузке, не должно быть объектом другого мода Windhawk: его код
    #     может быть выгружен раньше (см. devtxt::DropForeignModObject). Сразу
    #     после первого чтения значения в ReadLocalValueWithWorkaround.
    $fnPattern = '^winrt::Windows::Foundation::IInspectable ReadLocalValueWithWorkaround\('
    $s = Find-Index $lines $fnPattern
    $e = Find-BlockEnd $lines $s
    if ((Find-Index $lines $fnPattern ($e + 1) -Optional) -ge 0) { Fail 'ReadLocalValueWithWorkaround определена больше одного раза' }
    $v = -1
    for ($i = $s; $i -le $e; $i++) { if ($lines[$i] -match '^\s*auto value = ') { $v = $i; break } }
    if ($v -lt 0) { Fail 'в ReadLocalValueWithWorkaround не найдено "auto value = "' }
    while ($v -lt $e -and $lines[$v] -notmatch ';\s*$') { $v++ }
    if ($lines[$v] -notmatch ';\s*$') { Fail 'не найден конец "auto value = …;" в ReadLocalValueWithWorkaround' }
    $lines.Insert($v + 1, '    value = devtxt::DropForeignModObject(std::move(value), DependencyProperty::UnsetValue());  // [devtxt] не объект другого мода')
    }  # styler

    # 9. Точки входа Windhawk -> функции части, их вызывает диспетчер.
    $entry = @{}
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match '^\w[\w\s\*]*\bWh_Mod(\w+)\(.*\{\s*$') { $entry[$Matches[1]] = $lines[$i].Trim() }
        $lines[$i] = [regex]::Replace($lines[$i], '\bWh_Mod(Init|AfterInit|BeforeUninit|Uninit|SettingsChanged)\b', 'PartMod$1')
    }
    $sig = $info.Entry
    $expected = @($sig.Keys | Sort-Object)
    $names = @($entry.Keys | Sort-Object)
    if (Compare-Object $names $expected) {
        Fail "набор точек входа изменился: $($names -join ', ') (ожидалось $($expected -join ', ')). Поправьте Entry в `$Parts и диспетчер в devtxt-style.wh.cpp."
    }
    foreach ($k in $expected) {
        if ($entry[$k] -ne $sig[$k]) { Fail "сигнатура изменилась: '$($entry[$k])' вместо '$($sig[$k])'. Поправьте Entry в `$Parts и диспетчер." }
    }

    # 10. WinUI 2 у частей на UWP XAML живёт в переименованном namespace.
    if ($isWinUI2) {
        $i = Find-Index $lines '^namespace muxc = winrt::Microsoft::UI::Xaml::Controls;'
        $lines[$i] = 'namespace muxc = winrt::Microsoft_WinUI2::UI::Xaml::Controls;  // [devtxt] WinUI 2, см. общий пролог'
    }

    # 11. Имена окон-сообщений, свойств и мьютексов — свои у каждой части.
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match '\bWH_MOD_ID\b') {
            $lines[$i] = [regex]::Replace($lines[$i], '\bWH_MOD_ID\b', "WH_MOD_ID L`"_$partName`"")
        }
    }

    $body = $lines -join "`n"
    if ($body -match '(?m)^\s*#\s*include') { Fail 'остались #include' }
    if ($body -match 'statsTimerLastTime|kStatsBaseUrl|WindhawkStats_') { Fail 'остался код статистики' }

    return @{
        Body = $body; Includes = $includes; AbiBlock = $abiBlock; WinUI2 = $isWinUI2
        ModId = $modId; Version = $version; Settings = $settings
    }
}

function Get-PartPrologue([string]$partName) {
    $ns = "part_$partName"
    return @"
// [devtxt] Вызовы HookSymbols части (и WindhawkUtils::HookSymbols, и без
// квалификации) идут в обёртку ниже; #undef — сразу после namespace части.
#define HookSymbols DevtxtHookSymbols
namespace $ns {

// [devtxt] Обёртки API Windhawk для части: имена настроек и значений получают
// префикс "$partName.", хуки идут через общий реестр (см. devtxt::SetFunctionHook
// и devtxt::HookSymbols).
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

inline void Wh_FreeStringSetting(PCWSTR string) {
    devtxt::FreeStringSetting(string);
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

template <typename Prototype>
BOOL Wh_SetFunctionHookT(Prototype* targetFunction, Prototype* hookFunction, Prototype** originalFunction) {
    return devtxt::SetFunctionHook(L"$partName", reinterpret_cast<void*>(targetFunction),
                                   reinterpret_cast<void*>(hookFunction),
                                   reinterpret_cast<void**>(originalFunction));
}

inline bool DevtxtHookSymbols(HMODULE module, const ::WindhawkUtils::SYMBOL_HOOK* symbolHooks,
                              size_t symbolHooksCount, const WH_HOOK_SYMBOLS_OPTIONS* options = nullptr) {
    static_assert(sizeof(*symbolHooks) == sizeof(WH_SYMBOL_HOOK));
    return devtxt::HookSymbolsShared(L"$partName", module, reinterpret_cast<const WH_SYMBOL_HOOK*>(symbolHooks),
                               symbolHooksCount, options);
}
}  // namespace WindhawkUtils

using WindhawkUtils::DevtxtHookSymbols;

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

function Get-WinUI2Zone([string]$compilerInclude) {
    $w2 = Join-Path $compilerInclude 'winrt\winui2'
    $files = @(
        (Join-Path $w2 'impl\Microsoft.UI.Xaml.Controls.0.h'),
        (Join-Path $w2 'impl\Microsoft.UI.Xaml.Controls.1.h'),
        (Join-Path $w2 'impl\Microsoft.UI.Xaml.Controls.2.h'),
        (Join-Path $w2 'Microsoft.UI.Xaml.Controls.h'))
    foreach ($f in $files) { if (-not (Test-Path -LiteralPath $f)) { Fail "нет заголовка WinUI 2: $f" } }
    $names = New-Object Collections.Generic.SortedSet[string]
    foreach ($f in $files) {
        foreach ($m in [regex]::Matches([IO.File]::ReadAllText($f), '\bconsume_Microsoft_\w+\b')) { [void]$names.Add($m.Value) }
    }
    # Типы из других namespace Microsoft::*, которые WinUI 2 объявляет заранее
    # (WebView2 Core): у нас они наследуют настоящие, чтобы были полными.
    $fwd = @()
    $h0 = [IO.File]::ReadAllText($files[0])
    foreach ($m in [regex]::Matches($h0, '(?ms)^WINRT_EXPORT namespace winrt::Microsoft::(?!UI::Xaml::Controls\b)([\w:]+)\s*\{(.*?)^\}')) {
        $ns = $m.Groups[1].Value
        foreach ($t in [regex]::Matches($m.Groups[2].Value, '^\s*struct (\w+);', 'Multiline')) {
            $fwd += @{ Ns = $ns; Name = $t.Groups[1].Value }
        }
        if ($m.Groups[2].Value -match '\benum\b') { Fail "WinUI 2 заранее объявляет enum в winrt::Microsoft::$ns — блок WinUI 2 надо доработать" }
    }

    $out = New-Object Text.StringBuilder
    [void]$out.AppendLine('// Сгенерировано update-part.ps1 по заголовкам компилятора Windhawk, не править.')
    [void]$out.AppendLine('// WinUI 2 (Microsoft.UI.Xaml.Controls поверх Windows.UI.Xaml) нужен частям на')
    [void]$out.AppendLine('// UWP XAML, WinUI 3 с тем же namespace — части проводника. В одном файле они')
    [void]$out.AppendLine('// не уживаются, поэтому WinUI 2 подключается под именем winrt::Microsoft_WinUI2.')
    [void]$out.AppendLine('// Строковые имена типов (а по ним считаются IID шаблонных интерфейсов) и GUID')
    [void]$out.AppendLine('// при этом не меняются.')
    [void]$out.AppendLine('#undef WINRT_Microsoft_UI_Xaml_Controls_0_H')
    [void]$out.AppendLine('#undef WINRT_Microsoft_UI_Xaml_Controls_1_H')
    [void]$out.AppendLine('#undef WINRT_Microsoft_UI_Xaml_Controls_2_H')
    [void]$out.AppendLine('#undef WINRT_Microsoft_UI_Xaml_Controls_H')
    [void]$out.AppendLine('namespace winrt { namespace devtxt_RealMicrosoft = ::winrt::Microsoft; }')
    [void]$out.AppendLine('#pragma push_macro("Microsoft")')
    [void]$out.AppendLine('#define Microsoft Microsoft_WinUI2')
    foreach ($n in $names) { [void]$out.AppendLine("#define $n $($n -replace '^consume_Microsoft_', 'consume_WinUI2_Microsoft_')") }
    [void]$out.AppendLine('#include <winrt/winui2/impl/Microsoft.UI.Xaml.Controls.0.h>')
    foreach ($grp in ($fwd | Group-Object { $_.Ns })) {
        [void]$out.AppendLine("namespace winrt::Microsoft_WinUI2::$($grp.Name) {")
        foreach ($t in $grp.Group) {
            $real = "::winrt::devtxt_RealMicrosoft::$($t.Ns)::$($t.Name)"
            [void]$out.AppendLine("struct $($t.Name) : $real { using ${real}::$($t.Name); };")
        }
        [void]$out.AppendLine('}')
        [void]$out.AppendLine('namespace winrt::impl {')
        foreach ($t in $grp.Group) {
            [void]$out.AppendLine("template <> struct category<winrt::Microsoft_WinUI2::$($t.Ns)::$($t.Name)> { using type = class_category; };")
        }
        [void]$out.AppendLine('}')
    }
    [void]$out.AppendLine('#include <winrt/winui2/impl/Microsoft.UI.Xaml.Controls.1.h>')
    [void]$out.AppendLine('#include <winrt/winui2/impl/Microsoft.UI.Xaml.Controls.2.h>')
    [void]$out.AppendLine('#include <winrt/winui2/Microsoft.UI.Xaml.Controls.h>')
    [void]$out.AppendLine('#pragma pop_macro("Microsoft")')
    foreach ($n in $names) { [void]$out.AppendLine("#undef $n") }
    [void]$out.Append('static_assert(winrt::name_of<winrt::Microsoft_WinUI2::UI::Xaml::Controls::ItemsRepeater>() == L"Microsoft.UI.Xaml.Controls.ItemsRepeater");')
    # AppendLine пишет CRLF, а файл мода — в LF.
    return $out.ToString() -replace "`r`n", "`n"
}

# ---------------------------------------------------------------------------

if ($SourceFile -and $Part -eq 'all') { Fail '-SourceFile можно указать только вместе с -Part' }
if (-not (Test-Path -LiteralPath $ModFile)) { Fail "нет файла $ModFile" }

$text = [IO.File]::ReadAllText($ModFile, [Text.Encoding]::UTF8) -replace "`r`n", "`n"
if ($text -notmatch '(?m)^//\s*@compilerOptions\s+(.+?)\s*$') { Fail "в шапке $ModFile нет @compilerOptions" }
$ModCompilerOptions = @([regex]::Matches($Matches[1], '-l\S+') | ForEach-Object { $_.Value })
$settingsDir = Join-Path $PSScriptRoot 'upstream-settings'
New-Item -ItemType Directory -Force -Path $settingsDir | Out-Null

$selected = if ($Part -eq 'all') { @($Parts.Keys) } else { @($Part) }
$allIncludes = @()
$abiBlocks = @()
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

    $content = (Get-PartPrologue $p) + $r.Body + "`n}  // namespace part_$p`n#undef HookSymbols"
    $beginLine = "// >>>>> PART $p BEGIN | $($r.ModId) $($r.Version) | $Repo@$($src.Commit) | сгенерировано update-part.ps1, вручную не править"
    $text = Set-Region $text ">>>>> PART $p BEGIN" "// <<<<< PART $p END" $content $beginLine

    # Строка «Исходные моды» в шапке.
    # (?=\s|$), а не \b: иначе taskbar-volume-control совпал бы и с
    # taskbar-volume-control-per-app.
    $lineRegex = "(?m)^//   - $([regex]::Escape($r.ModId))(?=\s|$).*$"
    if ($text -notmatch $lineRegex) { Fail "в шапке нет строки '//   - $($r.ModId) …'" }
    $text = [regex]::Replace($text, $lineRegex, "//   - $($r.ModId) $($r.Version), $Repo@$($src.Commit)")

    $snapPath = Join-Path $settingsDir "$($r.ModId).yaml"
    $newSnap = ($r.Settings -join "`n") + "`n"
    $oldSnap = if (Test-Path -LiteralPath $snapPath) { [IO.File]::ReadAllText($snapPath) -replace "`r`n", "`n" } else { '' }
    if ($oldSnap -ne $newSnap) {
        [IO.File]::WriteAllText($snapPath, $newSnap, $Utf8NoBom)
        if ($oldSnap) {
            Write-Warning "Настройки $($r.ModId) изменились: см. git diff $snapPath и перенесите изменения в блок WindhawkModSettings (раздел '$p')."
        }
    }

    $allIncludes += $r.Includes
    if ($r.AbiBlock) { $abiBlocks += $r.AbiBlock }
}

# Общий блок ABI должен совпадать у всех частей и с прологом.
$abiBegin = '// >>>>> ABI BEGIN'
$abiEnd = '// <<<<< ABI END'
$bi = $text.IndexOf($abiBegin, [StringComparison]::Ordinal); $ei = $text.IndexOf($abiEnd, [StringComparison]::Ordinal)
$prologAbi = $text.Substring($text.IndexOf("`n", $bi, [StringComparison]::Ordinal) + 1, $ei - $text.IndexOf("`n", $bi, [StringComparison]::Ordinal) - 1).Trim()
foreach ($a in $abiBlocks) {
    if ($a.Trim() -ne $prologAbi) {
        Fail "блок windows.graphics.effects.interop.h в исходнике отличается от общего пролога — сравните и обновите пролог между '$abiBegin' и '$abiEnd'"
    }
}

# Заголовки, которых нет в прологе, — в блок дополнительных подключений.
$prologIncludes = [regex]::Matches($text.Substring(0, $text.IndexOf('>>>>> PART ', [StringComparison]::Ordinal)), '(?m)^#include\s*([<"].+?[>"])') | ForEach-Object { $_.Groups[1].Value }
$missing = @($allIncludes | Sort-Object -Unique | Where-Object { $prologIncludes -notcontains $_ })
if ($missing.Count) {
    Write-Warning "Новые заголовки в исходниках: $($missing -join ', '). Они добавлены в блок EXTRA INCLUDES; проверьте сборкой, что порядок подходит."
    $extraBegin = '// >>>>> EXTRA INCLUDES BEGIN'
    $bi = $text.IndexOf($extraBegin, [StringComparison]::Ordinal); $ei = $text.IndexOf('// <<<<< EXTRA INCLUDES END', [StringComparison]::Ordinal)
    $current = $text.Substring($text.IndexOf("`n", $bi, [StringComparison]::Ordinal) + 1, $ei - $text.IndexOf("`n", $bi, [StringComparison]::Ordinal) - 1).TrimEnd()
    $add = ($missing | ForEach-Object { "#include $_" }) -join "`n"
    $text = Set-Region $text $extraBegin '// <<<<< EXTRA INCLUDES END' (($current, $add | Where-Object { $_ }) -join "`n") $null
}

# Блок WinUI 2.
$compilerInclude = Join-Path $WindhawkPath 'Compiler\include'
if (Test-Path -LiteralPath $compilerInclude) {
    $text = Set-Region $text '// >>>>> WINUI2 BEGIN' '// <<<<< WINUI2 END' (Get-WinUI2Zone $compilerInclude) $null
} else {
    Write-Warning "Нет $compilerInclude — блок WinUI 2 оставлен как был."
}

[IO.File]::WriteAllText($ModFile, $text, $Utf8NoBom)
Write-Host "Записано: $ModFile"

if ($Build) {
    & (Join-Path $PSScriptRoot 'build-mod.ps1') $ModFile -WindhawkPath $WindhawkPath
    exit $LASTEXITCODE
}

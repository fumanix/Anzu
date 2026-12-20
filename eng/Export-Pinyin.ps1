# Build-time only. Each line maps one code point in the two CJK ranges used by ProgramSource.
# Source: ToolGood.Words.Pinyin 3.1.0.3, MIT (see notices/licenses).
$ErrorActionPreference = 'Stop'
$dll = "$env:USERPROFILE\.nuget\packages\toolgood.words.pinyin\3.1.0.3\lib\netstandard2.1\ToolGood.Words.Pinyin.dll"
[void][Reflection.Assembly]::LoadFrom($dll)
$rows = foreach ($code in (0x3400..0x4DBF + 0x4E00..0x9FFF)) {
    $readings = [ToolGood.Words.Pinyin.WordsHelper]::GetAllPinyin([char]$code,$false)
    ($readings -join ',').ToUpperInvariant()
}
if ($rows.Count -ne 27584 -or $rows[0x5FAE-0x3440] -ne 'WEI') { throw 'Unexpected pinyin table' }
[IO.File]::WriteAllLines((Join-Path $PSScriptRoot '..\src\Redbrim.App\Sources\Pinyin.txt'),[string[]]$rows,[Text.UTF8Encoding]::new($false))

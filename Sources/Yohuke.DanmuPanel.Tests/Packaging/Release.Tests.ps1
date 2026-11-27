#Requires -Version 7.2
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.7.1' }

BeforeAll {
    $repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
    $releasePath = Join-Path $repository 'release.ps1'
    . (Join-Path $repository 'Packaging/Windows/Yohuke.DanmuPanel.WindowsInstaller.ps1')
    $parseErrors = $null
    $tokens = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile($releasePath, [ref]$tokens, [ref]$parseErrors)

    if ($parseErrors.Count -gt 0)
    {
        throw ($parseErrors | Out-String)
    }

    foreach ($statement in $ast.EndBlock.Statements)
    {
        if ($statement -is [Management.Automation.Language.FunctionDefinitionAst])
        {
            . ([scriptblock]::Create($statement.Extent.Text))
        }
    }
}

Describe 'Release platform boundaries' {
    BeforeEach {
        $repoRoot = Join-Path $TestDrive "repo with spaces-$([Guid]::NewGuid().ToString('N'))"
        $coreProjectPath = Join-Path $repoRoot 'Core/Sources/Yohuke.DanmuCore/Yohuke.DanmuCore.csproj'
        $solutionPath = Join-Path $repoRoot 'Sources/Yohuke.DanmuPanel.sln'
        $projectPath = Join-Path $repoRoot 'Sources/Yohuke.DanmuPanel/Yohuke.DanmuPanel.csproj'
        $iconPath = Join-Path $repoRoot 'Sources/Yohuke.DanmuPanel/Assets/favicon.ico'
        $macReadmePath = Join-Path $repoRoot 'Packaging/macOS/README.txt'
        $windowsInstallerScriptPath = Join-Path $repoRoot 'Packaging/Windows/Yohuke.DanmuPanel.WindowsInstaller.ps1'
        $windowsInstallerTemplatePath = Join-Path $repoRoot 'Packaging/Windows/Yohuke.DanmuPanel.WindowsInstaller.nsi'
        $publishRoot = Join-Path $repoRoot 'Artifacts/Publish'
        $appName = 'Yohuke Danmu Panel'
        $executableName = 'Yohuke.DanmuPanel'
        $Configuration = 'Release'
        $MacCodeSignIdentity = '-'
        $NsisPath = $null
        $Version = $null
        $RuntimeIdentifier = $null
        $SkipRestore = $false
        $Clean = $false

        foreach ($path in @($solutionPath, $projectPath, $coreProjectPath, $iconPath, $windowsInstallerScriptPath, $windowsInstallerTemplatePath))
        {
            New-Item -ItemType Directory -Path (Split-Path $path -Parent) -Force | Out-Null
            Set-Content -LiteralPath $path -Value ''
        }

        Set-Content -LiteralPath $projectPath -Value '<Project><PropertyGroup><AssemblyVersion>1.2.3</AssemblyVersion></PropertyGroup></Project>'
        New-Item -ItemType Directory -Path $publishRoot -Force | Out-Null
        $existingArtifact = Join-Path $publishRoot 'existing.txt'
        Set-Content -LiteralPath $existingArtifact -Value 'existing artifact'

        Mock Assert-CommandExists {}
        Mock Invoke-DotNet {}
        Mock Publish-Runtime {}
        Mock Assert-LanguagePacks {}
        Mock Resolve-WindowsNsisCompiler { [pscustomobject]@{ Path = 'fixture-makensis'; Version = [version]'3.13' } }
        Mock New-WindowsInstaller { Join-Path $publishRoot 'fixture-setup.exe' }
        Mock New-MacAppBundle {}
        Mock Sign-MacAppBundle {}
        Mock New-MacDmg {}
        Mock Write-Host {}
        Mock Assert-PathExists {} -ParameterFilter { $Description -eq 'Windows executable' }
    }

    It 'checks the Core submodule before cleaning or restoring' {
        Mock Get-ReleaseHost { 'Windows' }
        $Clean = $true
        Remove-Item -LiteralPath $coreProjectPath

        { Invoke-Release } | Should -Throw '*Core submodule*'

        Get-Content -LiteralPath $existingArtifact | Should -Be 'existing artifact'
        Should -Invoke Invoke-DotNet -Times 0 -Exactly
        Should -Invoke Publish-Runtime -Times 0 -Exactly
    }

    It 'publishes Windows without macOS prerequisites for <Selection>' -ForEach @(
        @{ Selection = 'the Windows default'; HostPlatform = 'Windows'; Target = $null }
        @{ Selection = 'an explicit Windows target on Windows'; HostPlatform = 'Windows'; Target = 'win-x64' }
        @{ Selection = 'an explicit Windows target on macOS'; HostPlatform = 'macOS'; Target = 'win-x64' }
    ) {
        Mock Get-ReleaseHost { $HostPlatform }
        $RuntimeIdentifier = $Target

        Invoke-Release

        Should -Invoke Publish-Runtime -Times 1 -Exactly -ParameterFilter {
            $RuntimeIdentifier -eq 'win-x64' -and
            $OutputPath -eq (Join-Path $publishRoot 'win-x64') -and
            $PublishVersion -eq '1.2.3'
        }
        Should -Invoke Resolve-WindowsNsisCompiler -Times 1 -Exactly
        Should -Invoke Assert-LanguagePacks -Times 1 -Exactly -ParameterFilter {
            $Directory -eq (Join-Path $publishRoot 'win-x64/i18n')
        }
        Should -Invoke New-WindowsInstaller -Times 1 -Exactly -ParameterFilter {
            $PayloadDirectory -eq (Join-Path $publishRoot 'win-x64') -and
            $PublishDirectory -eq $publishRoot -and
            $ProductVersion -eq '1.2.3' -and $NsisCompiler -eq 'fixture-makensis' -and $IconPath -eq $iconPath
        }
        Should -Invoke Assert-CommandExists -Times 0 -Exactly -ParameterFilter { $Name -ne 'dotnet' }
        Should -Invoke New-MacAppBundle -Times 0 -Exactly
        Should -Invoke Sign-MacAppBundle -Times 0 -Exactly
        Should -Invoke New-MacDmg -Times 0 -Exactly
        Test-Path -LiteralPath $macReadmePath | Should -BeFalse
    }

    It 'publishes only macOS when requested and forwards the version and signing identity' {
        Mock Get-ReleaseHost { 'macOS' }
        $RuntimeIdentifier = 'osx-arm64'
        New-Item -ItemType Directory -Path (Split-Path $macReadmePath -Parent) -Force | Out-Null
        Set-Content -LiteralPath $macReadmePath -Value 'first launch guide'
        $Version = '2.3.4.5'
        $MacCodeSignIdentity = 'Developer ID Application: Fixture'
        Remove-Item -LiteralPath (Split-Path $windowsInstallerScriptPath -Parent) -Recurse

        Invoke-Release

        Should -Invoke Publish-Runtime -Times 1 -Exactly -ParameterFilter {
            $RuntimeIdentifier -eq 'osx-arm64' -and
            $OutputPath -eq (Join-Path $publishRoot 'osx-arm64/publish') -and
            $PublishVersion -eq '2.3.4.5'
        }
        Should -Invoke New-MacAppBundle -Times 1 -Exactly -ParameterFilter {
            $Version -eq '2.3.4.5' -and
            $BundlePath -eq (Join-Path $publishRoot 'osx-arm64/Yohuke Danmu Panel.app')
        }
        Should -Invoke Sign-MacAppBundle -Times 1 -Exactly -ParameterFilter {
            $Identity -eq 'Developer ID Application: Fixture'
        }
        Should -Invoke New-MacDmg -Times 1 -Exactly -ParameterFilter {
            $ReadmePath -eq $macReadmePath -and
            $OutputPath -eq (Join-Path $publishRoot 'Yohuke-Danmu-Panel-2.3.4.5-osx-arm64.dmg')
        }
        Should -Invoke New-WindowsInstaller -Times 0 -Exactly
        Should -Invoke Resolve-WindowsNsisCompiler -Times 0 -Exactly
    }

    It 'publishes the Windows installer before the macOS DMG by default on macOS' {
        Mock Get-ReleaseHost { 'macOS' }
        New-Item -ItemType Directory -Path (Split-Path $macReadmePath -Parent) -Force | Out-Null
        Set-Content -LiteralPath $macReadmePath -Value 'first launch guide'
        $explicitCompilerPath = Join-Path $repoRoot 'NSIS with spaces/makensis'
        $NsisPath = $explicitCompilerPath
        $releaseEvents = [System.Collections.Generic.List[string]]::new()
        Mock Publish-Runtime { $releaseEvents.Add("publish $RuntimeIdentifier") }
        Mock New-WindowsInstaller {
            $releaseEvents.Add('package win-x64')
            Join-Path $publishRoot 'fixture-setup.exe'
        }
        Mock New-MacDmg { $releaseEvents.Add('package osx-arm64') }

        Invoke-Release

        ($releaseEvents -join ', ') | Should -Be 'publish win-x64, package win-x64, publish osx-arm64, package osx-arm64'
        Should -Invoke Resolve-WindowsNsisCompiler -Times 1 -Exactly -ParameterFilter { $NsisPath -eq $explicitCompilerPath }
        Should -Invoke Invoke-DotNet -Times 1 -Exactly -ParameterFilter {
            $Arguments.Count -eq 2 -and $Arguments[0] -eq 'restore' -and $Arguments[1] -eq $solutionPath
        }
    }

    It 'checks the <Missing> prerequisite for a dual release before cleaning or building either target' -ForEach @(
        @{ Missing = 'NSIS compiler' }
        @{ Missing = 'macOS tool' }
    ) {
        Mock Get-ReleaseHost { 'macOS' }
        New-Item -ItemType Directory -Path (Split-Path $macReadmePath -Parent) -Force | Out-Null
        Set-Content -LiteralPath $macReadmePath -Value 'first launch guide'
        $Clean = $true

        if ($Missing -eq 'NSIS compiler')
        {
            Mock Resolve-WindowsNsisCompiler { throw 'NSIS compiler unavailable.' }
        }
        else
        {
            Mock Assert-CommandExists { throw 'hdiutil unavailable.' } -ParameterFilter { $Name -eq 'hdiutil' }
        }

        { Invoke-Release } | Should -Throw '*unavailable*'

        Get-Content -LiteralPath $existingArtifact | Should -Be 'existing artifact'
        Should -Invoke Invoke-DotNet -Times 0 -Exactly
        Should -Invoke Publish-Runtime -Times 0 -Exactly
    }

    It 'checks missing <Missing> before cleaning or restoring on Windows' -ForEach @(
        @{ Missing = 'builder' }
        @{ Missing = 'template' }
        @{ Missing = 'compiler' }
    ) {
        Mock Get-ReleaseHost { 'Windows' }
        $Clean = $true

        if ($Missing -eq 'builder')
        {
            Remove-Item -LiteralPath $windowsInstallerScriptPath
        }
        elseif ($Missing -eq 'template')
        {
            Remove-Item -LiteralPath $windowsInstallerTemplatePath
        }
        else
        {
            Mock Resolve-WindowsNsisCompiler { throw 'NSIS compiler unavailable.' }
        }

        { Invoke-Release } | Should -Throw

        Get-Content -LiteralPath $existingArtifact | Should -Be 'existing artifact'
        Should -Invoke Invoke-DotNet -Times 0 -Exactly
        Should -Invoke Publish-Runtime -Times 0 -Exactly
    }

    It 'forwards the explicit NSIS compiler path on Windows' {
        Mock Get-ReleaseHost { 'Windows' }
        $NsisPath = 'C:\NSIS with spaces\makensis.exe'

        Invoke-Release

        Should -Invoke Resolve-WindowsNsisCompiler -Times 1 -Exactly -ParameterFilter {
            $NsisPath -eq 'C:\NSIS with spaces\makensis.exe'
        }
    }

    It 'rejects the NSIS compiler option for a macOS-only release before cleaning output' {
        Mock Get-ReleaseHost { 'macOS' }
        $RuntimeIdentifier = 'osx-arm64'
        $NsisPath = 'makensis'
        $Clean = $true

        { Invoke-Release } | Should -Throw '*NsisPath is only supported*'

        Get-Content -LiteralPath $existingArtifact | Should -Be 'existing artifact'
        Should -Invoke Invoke-DotNet -Times 0 -Exactly
    }

    It 'checks missing <Missing> before cleaning or restoring' -ForEach @(
        @{ Missing = 'guide' }
        @{ Missing = 'sips' }
        @{ Missing = 'iconutil' }
        @{ Missing = 'codesign' }
        @{ Missing = 'xattr' }
        @{ Missing = 'chmod' }
        @{ Missing = 'ditto' }
        @{ Missing = 'hdiutil' }
        @{ Missing = 'ln' }
    ) {
        Mock Get-ReleaseHost { 'macOS' }
        $RuntimeIdentifier = 'osx-arm64'
        $Clean = $true

        if ($Missing -ne 'guide')
        {
            New-Item -ItemType Directory -Path (Split-Path $macReadmePath -Parent) -Force | Out-Null
            Set-Content -LiteralPath $macReadmePath -Value 'first launch guide'
            Mock Assert-CommandExists { throw "Missing tool: $Name" } -ParameterFilter { $Name -eq $Missing }
        }

        { Invoke-Release } | Should -Throw

        Get-Content -LiteralPath $existingArtifact | Should -Be 'existing artifact'
        Should -Invoke Invoke-DotNet -Times 0 -Exactly
        Should -Invoke Publish-Runtime -Times 0 -Exactly
    }

    It 'rejects unsupported hosts before changing output' {
        Mock Get-ReleaseHost { throw 'Unsupported release host.' }
        $Clean = $true

        { Invoke-Release } | Should -Throw '*Unsupported release host*'

        Get-Content -LiteralPath $existingArtifact | Should -Be 'existing artifact'
        Should -Invoke Invoke-DotNet -Times 0 -Exactly
        Should -Invoke Publish-Runtime -Times 0 -Exactly
    }

    It 'rejects a macOS target on Windows before changing output' {
        Mock Get-ReleaseHost { 'Windows' }
        $RuntimeIdentifier = 'osx-arm64'
        $Clean = $true

        { Invoke-Release } | Should -Throw '*osx-arm64 release target requires macOS*'

        Get-Content -LiteralPath $existingArtifact | Should -Be 'existing artifact'
        Should -Invoke Invoke-DotNet -Times 0 -Exactly
        Should -Invoke Publish-Runtime -Times 0 -Exactly
    }

    It 'rejects an unknown target at the release entry point' {
        { & $releasePath -RuntimeIdentifier 'win-arm64' -OutputDirectory $publishRoot -Clean } | Should -Throw '*win-arm64*'

        Get-Content -LiteralPath $existingArtifact | Should -Be 'existing artifact'
    }

    It 'rejects an invalid version before cleaning output' {
        Mock Get-ReleaseHost { 'Windows' }
        $Version = 'invalid'
        $Clean = $true

        { Invoke-Release } | Should -Throw '*Version must use*'

        Get-Content -LiteralPath $existingArtifact | Should -Be 'existing artifact'
        Should -Invoke Invoke-DotNet -Times 0 -Exactly
        Should -Invoke Publish-Runtime -Times 0 -Exactly
    }

    It 'honors SkipRestore while still publishing both default macOS targets' {
        Mock Get-ReleaseHost { 'macOS' }
        New-Item -ItemType Directory -Path (Split-Path $macReadmePath -Parent) -Force | Out-Null
        Set-Content -LiteralPath $macReadmePath -Value 'first launch guide'
        $SkipRestore = $true

        Invoke-Release

        Should -Invoke Invoke-DotNet -Times 0 -Exactly
        Should -Invoke Publish-Runtime -Times 1 -Exactly -ParameterFilter { $RuntimeIdentifier -eq 'win-x64' }
        Should -Invoke Publish-Runtime -Times 1 -Exactly -ParameterFilter { $RuntimeIdentifier -eq 'osx-arm64' }
    }

    It 'rejects version component <Value> before cleaning output' -ForEach @(
        @{ Value = '1.2.65535' }
        @{ Value = '9999999999999999.0' }
    ) {
        Mock Get-ReleaseHost { 'Windows' }
        $Version = $Value
        $Clean = $true

        { Invoke-Release } | Should -Throw '*between 0 and 65534*'

        Get-Content -LiteralPath $existingArtifact | Should -Be 'existing artifact'
        Should -Invoke Invoke-DotNet -Times 0 -Exactly
    }

    It 'cleans existing output only after prerequisites have passed' {
        Mock Get-ReleaseHost { 'Windows' }
        $Clean = $true

        Invoke-Release

        Test-Path -LiteralPath $existingArtifact | Should -BeFalse
        Test-Path -LiteralPath $publishRoot -PathType Container | Should -BeTrue
        Should -Invoke Invoke-DotNet -Times 1 -Exactly -ParameterFilter {
            $Arguments.Count -eq 2 -and $Arguments[0] -eq 'restore' -and $Arguments[1] -eq $solutionPath
        }
        Should -Invoke Publish-Runtime -Times 1 -Exactly -ParameterFilter { $RuntimeIdentifier -eq 'win-x64' }
    }
}

Describe 'Release host detection' {
    It 'detects the actual release host' {
        if ($IsWindows)
        {
            Get-ReleaseHost | Should -Be 'Windows'
        }
        elseif ($IsMacOS)
        {
            Get-ReleaseHost | Should -Be 'macOS'
        }
        else
        {
            { Get-ReleaseHost } | Should -Throw '*Unsupported release host*'
        }
    }
}

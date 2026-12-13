<#
.SYNOPSIS
	Publishes the Dataphor Windows client as a ClickOnce deployment: the folder a site copies to a web server or a
	file share, from which a user installs the client by opening one link and picks up every later release from the
	same link.

.DESCRIPTION
	Two commands do the work. `dotnet publish` produces the payload - the client and everything it needs - and
	`dotnet-mage` writes the two ClickOnce manifests over that folder and signs them.

	WHY A SCRIPT AND NOT AN MSBUILD PUBLISH PROFILE. The modernization plan's WS9 row says "dotnet publish with a
	ClickOnce profile", and that does not work with the .NET SDK alone. Measured 2026-12-01 on SDK 10.0.204:
	Microsoft.NET.Sdk.Publish ships publish protocols for the file system, MSDeploy, Kudu, ZipDeploy, OneDeploy and
	containers, and none for ClickOnce - the ClickOnce targets for .NET desktop applications come with Visual Studio,
	which nothing else in this repository needs. So the deployment is produced here instead, by calling two
	documented tools in order. REPLACE THIS SCRIPT WITH A PUBLISH PROFILE if a later .NET SDK ships a ClickOnce
	publish protocol of its own: everything below would then be two properties and a target, and nothing about the
	deployment itself would have to change.

	`dotnet-mage` is the .NET port of the ClickOnce manifest tool (`mage.exe`). It is neither in this repository nor
	in the SDK; install it once per machine, and record the version in the release notes:

		dotnet tool install --global Microsoft.DotNet.Mage --version 10.0.0

	THE PAYLOAD IS SELF-CONTAINED, so the client needs no .NET installed on a user's machine. The alternative costs a
	site more than it saves: the client needs three shared frameworks, not one - Microsoft.NETCore.App,
	Microsoft.WindowsDesktop.App and Microsoft.AspNetCore.App, the last because the client can host a server in its
	own process for an in-process alias that is not embedded - so a machine with only the .NET Desktop Runtime cannot
	start it. Requiring the ASP.NET Core runtime on every end-user desktop is the problem decision D10 took
	self-contained publishing to avoid for the server. Measured 2026-12-01 in Release with SatelliteResourceLanguages=en
	and no .pdb files: self-contained 447 files and 214.4 MiB, framework-dependent 61 files and 34.5 MiB - or 451 and
	63 with the licence files Copy-LicenceFilesToPayload has added since (four of them and two, 186 KB and 54 KB,
	counted rather than re-published). Those count the finished version folder - the published files plus
	Launcher.exe, the icon, the licence files and the application manifest - which is what this script prints when it
	ends and what AGENTS.md and the user's guide quote. ClickOnce updates are differential after the first install, so
	the difference is a first-install cost and a per-changed-file cost thereafter. -FrameworkDependent publishes the
	smaller payload for a site that would rather manage the two runtimes itself.

	SIGNING. This repository ships no certificate and must not: it is public. Without -CertificateFile or
	-CertificateThumbprint the manifests are unsigned, which ClickOnce will still install - with a blunter prompt and
	no publisher name. A site signs with its own code-signing certificate, and must then keep using the same one: the
	certificate's public key is part of the deployment's identity, so changing it makes every existing installation
	refuse to update. docs/users-guide/deploying-the-windows-client.md says this to an operator.

	WHAT IT PRODUCES.

		<OutputPath>\
		  WindowsClient.application                 the link a user opens, and the address an installed client re-reads
		  Application Files\
		    WindowsClient_4_0_0_1\                  one folder per published version
		      WindowsClient.exe.manifest            the application manifest: every file in this folder, with its hash
		      Launcher.exe                          ClickOnce's entry point for a .NET program (see Add-Launcher below)
		      LICENSE.txt                           the product's licence
		      THIRD-PARTY-NOTICES*.txt              the third-party notices (see Copy-LicenceFilesToPayload below)
		      WindowsClient.exe, *.dll, ...         the client and everything it needs

	Copy the whole folder to the address given as -DeploymentUrl. Publishing a later version adds a folder beside the
	first and rewrites WindowsClient.application; the older version folders are what an installed client rolls back
	to, so leave them where they are.

.PARAMETER DeploymentUrl
	The address the deployment will be copied to - an http(s) URL, a UNC path or a local folder. Required, and
	deliberately without a default: an installed client reads this address and no other for its updates, so moving a
	deployment orphans every installation made from it. (The legacy project had an internal file server's name
	committed to it as the default, which is the mistake this parameter exists to prevent.)

.PARAMETER Version
	The deployment's four-part version, for example 4.0.0.1. ClickOnce decides whether an update exists by comparing
	this, so every publish of a different payload needs a higher one. There is no default: the assembly version is
	4.0.0.0 in every build, which would make every release look like the same one.

.PARAMETER Configuration
	Debug or Release. Release for anything a user installs.

.PARAMETER OutputPath
	Where to build the deployment. The default is artifacts\clickonce\<configuration> in this repository. Re-running
	for a version already there is safe when the payload has not changed and refuses rather than overwriting when it
	has; see -Force.

.PARAMETER ProductName
	The name a user sees - on the Start-menu entry, in Add/Remove Programs and in the install prompt. It is also part
	of the deployment's identity, so changing it between releases orphans existing installations exactly as changing
	the address or the certificate does. Pick one and keep it.

.PARAMETER Publisher
	The publisher name a user sees, and the Start-menu folder the entry goes in.

.PARAMETER SupportUrl
	A page an operator can send a user to, shown in Add/Remove Programs. Optional.

.PARAMETER CertificateFile
	A code-signing certificate (.pfx) to sign both manifests with, with -CertificatePassword if it needs one. Mutually
	exclusive with -CertificateThumbprint.

.PARAMETER CertificatePassword
	The password for -CertificateFile, as a SecureString. It reaches `dotnet-mage` on its command line whatever this
	script does, so a certificate in the machine's store (-CertificateThumbprint) is the better route where there is a
	choice.

.PARAMETER CertificateThumbprint
	The thumbprint of a code-signing certificate in the current user's or the machine's certificate store, to sign
	both manifests with. Mutually exclusive with -CertificateFile.

.PARAMETER TimestampUrl
	An RFC 3161 timestamp service, so that the signatures stay verifiable after the certificate expires. Only used
	when the manifests are signed.

.PARAMETER FrameworkDependent
	Publish a payload that needs .NET installed on the user's machine - both the Windows Desktop and the ASP.NET Core
	10 runtimes, for the reason in the description. Smaller, and a site's own problem to install.

.PARAMETER MapFileExtensions
	Publish every payload file with a `.deploy` extension added, and record that in the deployment manifest. Use this
	where the web server would otherwise refuse to serve the payload: one MIME type for `.deploy` then covers the
	whole payload instead of one per extension in it. Nothing changes for a file share.

.PARAMETER Force
	Replace a version folder already in the output whose payload differs from the one just built. Without it that is
	an error, because two different payloads under one version produce a deployment that never updates.

.EXAMPLE
	.\Publish-WindowsClient.ps1 -DeploymentUrl https://apps.example.com/dataphor-client -Version 4.0.0.1

.EXAMPLE
	.\Publish-WindowsClient.ps1 -DeploymentUrl \\fileserver\apps\dataphor-client -Version 4.0.0.2 `
		-CertificateThumbprint 9a0b1c2d3e4f5061728394a5b6c7d8e9f0a1b2c3 -MapFileExtensions

.NOTES
	Windows PowerShell 5.1, like tools/installer-test/Test-Installer.ps1: no ternary, null-coalescing or pipeline
	chain operators here.
#>
[CmdletBinding()]
param
(
	[Parameter(Mandatory = $true)]
	[string] $DeploymentUrl,

	[Parameter(Mandatory = $true)]
	[string] $Version,

	[ValidateSet('Debug', 'Release')]
	[string] $Configuration = 'Release',

	[string] $OutputPath,

	[string] $ProductName = 'Dataphor Windows Client',

	[string] $Publisher = 'Alphora',

	[string] $SupportUrl,

	[string] $CertificateFile,

	[System.Security.SecureString] $CertificatePassword,

	[string] $CertificateThumbprint,

	[string] $TimestampUrl,

	[switch] $FrameworkDependent,

	[switch] $MapFileExtensions,

	[switch] $Force
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

# ---------------------------------------------------------------------------------------------------------------------
# The names in the deployment. Three of them are compatibility surfaces: a site's install link ends in
# WindowsClient.application, its shortcuts and its documentation name WindowsClient.exe, and an application manifest
# must be called <something>.manifest. "Application Files" is what Visual Studio's publish has always called the
# folder; nothing requires it, and an operator looking at a 3.x deployment beside a 4.0 one should see the same shape.
# ---------------------------------------------------------------------------------------------------------------------

$RepositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$ClientProject = Join-Path $RepositoryRoot 'src\windows\WindowsClient\Frontend.Client.Windows.Executable.csproj'
$ClientIcon = Join-Path $RepositoryRoot 'src\windows\WindowsClient\WinClient2.ico'
$LicenseFile = Join-Path $RepositoryRoot 'LICENSE'
$ThirdPartyNoticesFile = Join-Path $RepositoryRoot 'THIRD-PARTY-NOTICES.txt'

# The .NET runtime packs a self-contained payload carries its copy of the runtime from, and the name each one's own
# third-party notice is published under. $null is a pack that carries no notice file of its own:
# Microsoft.WindowsDesktop.App.Runtime.win-x64 ships only a LICENSE (re-checked 2026-12-12 on the 10.0.16 packs), its
# third-party content being covered by the base runtime's file. The install image installs the same two files under
# these same two names, and THIRD-PARTY-NOTICES.txt names them in its opening.
$RuntimePackNotices = @{
	'Microsoft.NETCore.App.Runtime.win-x64' = 'THIRD-PARTY-NOTICES-dotnet-runtime.txt'
	'Microsoft.AspNetCore.App.Runtime.win-x64' = 'THIRD-PARTY-NOTICES-aspnetcore-runtime.txt'
	'Microsoft.WindowsDesktop.App.Runtime.win-x64' = $null
}

$DeploymentManifestName = 'WindowsClient.application'
$ApplicationManifestName = 'WindowsClient.exe.manifest'
$ApplicationFilesFolderName = 'Application Files'

# The program ClickOnce's launcher starts. Deliberately the apphost and not WindowsClient.dll, which the launcher
# would also accept: given a .dll it looks for a dotnet host on the machine, and a self-contained payload carries its
# runtime in the apphost instead and must not depend on one being installed.
$EntryPointFileName = 'WindowsClient.exe'

# The payload is win-x64 only, like the install image: the product is published for one architecture (plan decision
# D10).
#
# The manifests say "msil" all the same, and must. ClickOnce's entry point is mage's own Launcher.exe (see step 3),
# which is architecture-neutral, and the validator in System.Deployment requires the entry point's architecture to
# match the manifest's own. Measured 2026-12-01 with -Processor amd64, which is what the payload really is: mage warns
# MSB3187 ("Referenced assembly Launcher.exe targets a different processor than the application") and the install then
# fails outright with "Cannot continue. The application is improperly formatted", whose log says
# ManifestSemanticValidation / "Specified <entryPoint> is not valid". With msil both warnings go and the deployment
# installs.
#
# NOTE: the cost of msil is that ClickOnce will not refuse the install on a machine the payload cannot run on, because
# msil means "any" - which today means a 32-bit Windows, of which there is no current edition, and an ARM64 Windows
# emulates x64. It becomes work if the client is ever published for more than one architecture: a launcher per
# architecture, and a deployment per architecture to point each at.
$RuntimeIdentifier = 'win-x64'
$Processor = 'msil'

$script:StepNumber = 0

function Write-Step
{
	param ([string] $Title)

	$script:StepNumber++
	Write-Host ''
	Write-Host ("== {0}. {1}" -f $script:StepNumber, $Title) -ForegroundColor Cyan
}

function Invoke-Tool
{
	<#
		Runs a command, shows it, and stops the script if it fails. Every external call goes through here so that a
		failure anywhere leaves the staging folder behind and the output folder untouched - see Publish step 2.
	#>
	param
	(
		[string] $FilePath,
		[string[]] $Arguments,
		[string[]] $SecretArguments = @()
	)

	$shown = $Arguments
	if ($SecretArguments.Count -gt 0)
	{
		$shown = $Arguments + @('<secret arguments omitted>')
	}
	Write-Host ("   {0} {1}" -f $FilePath, ($shown -join ' ')) -ForegroundColor DarkGray

	& $FilePath @($Arguments + $SecretArguments)
	if ($LASTEXITCODE -ne 0)
	{
		throw "$FilePath failed with exit code $LASTEXITCODE."
	}
}

function ConvertFrom-SecureStringToPlainText
{
	param ([System.Security.SecureString] $Value)

	$pointer = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($Value)
	try
	{
		return [System.Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)
	}
	finally
	{
		[System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
	}
}

function Get-PayloadRuntimePack
{
	<#
		The .NET runtime packs a published payload carries, read off its own .deps.json, as a hashtable of package id
		to version. A framework-dependent payload carries no runtime and this is empty.

		A .deps.json names a runtime pack "runtimepack.<package id>/<version>" among its libraries, which is the same
		entry tools/notices-check reads to decide what the install image ships.
	#>
	param ([string] $PayloadPath)

	$depsFileName = $EntryPointFileName -replace '\.exe$', '.deps.json'
	$depsPath = Join-Path $PayloadPath $depsFileName
	if (-not (Test-Path -LiteralPath $depsPath))
	{
		throw "The published payload has no $depsFileName, so there is no way to tell which .NET runtime it carries - and that runtime's own licence notices have to be published with it. Looked in '$PayloadPath'."
	}

	$deps = Get-Content -LiteralPath $depsPath -Raw | ConvertFrom-Json
	$packs = @{}
	$libraries = $deps.PSObject.Properties['libraries']
	if ($libraries -ne $null)
	{
		foreach ($library in $libraries.Value.PSObject.Properties)
		{
			if ($library.Name.StartsWith('runtimepack.', [System.StringComparison]::Ordinal))
			{
				$identity = $library.Name.Substring('runtimepack.'.Length)
				$separator = $identity.LastIndexOf('/')
				$packs[$identity.Substring(0, $separator)] = $identity.Substring($separator + 1)
			}
		}
	}
	return $packs
}

function Get-NuGetPackagesFolder
{
	<#
		Where NuGet puts a restored package, as MSBuild resolves it - never a spelled path, because NUGET_PACKAGES or
		a nuget.config can put it anywhere. Not through Invoke-Tool, which shows a command and checks its exit code
		but does not hand back its output.
	#>
	$lines = @(& dotnet msbuild $ClientProject '-getProperty:NuGetPackageRoot')
	if ($LASTEXITCODE -ne 0)
	{
		throw "Could not read the NuGetPackageRoot property from $ClientProject (dotnet msbuild exited with $LASTEXITCODE)."
	}
	$folder = ($lines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -Last 1)
	if ([string]::IsNullOrWhiteSpace($folder))
	{
		throw "dotnet msbuild reported no NuGetPackageRoot for $ClientProject, so the .NET runtime's own licence notices cannot be found."
	}
	return $folder.Trim()
}

function Copy-LicenceFilesToPayload
{
	<#
		Puts the product's licence and the third-party licence notices in the payload: a ClickOnce deployment installs
		other people's code too, and most of the licences involved require their notice to accompany the binaries. The
		payload is what a user's machine ends up with, and mage builds the application manifest by reading this folder,
		so a file put here is in the deployment with no list to edit.

		The product's notice covers every component the *installer* ships, which is a superset of what this payload
		carries - the client needs no catalog store and no server-side library. That is deliberate and harmless: it
		tells a reader about components this deployment does not carry, which is better than leaving out one it does.

		NOTE: the install image publishes the same two notices, in MSBuild, in installer\image\InstallImage.csproj -
		the same rule in two languages, because the two deployments are built by different machinery and neither can
		call the other. The two halves no longer find the pack the same way, and deliberately: since
		bug-installer-build-cannot-find-the-runtime-notice-in-ci the image asks the SDK where it resolved each shared
		framework to, because an MSBuild evaluation there cannot count on knowing the packages folder at all. This
		script can know it - it reads NuGetPackageRoot out of a restored project in a process of its own, and throws
		naming the path when that comes back empty - so joining the folder to the pack's id and version is still sound
		here. What it is not is future-proof: an SDK that resolved a runtime pack outside the packages folder would
		break this half and not that one, and the image project's way is then the one to copy. If a third consumer ever
		needs the rule, move it somewhere all of them can read rather than writing it a third time.
	#>
	param ([string] $PayloadPath)

	# The repository's licence file has no extension and the payload's copy is given one. Every other file in the
	# payload has an extension a web server has a MIME type for, and an extensionless file is the one case an
	# operator cannot answer that way - a static file server with no mapping for it refuses the request, and the
	# install then fails naming a file it could not read. -MapFileExtensions covers it, but needing that switch to
	# serve a licence file is a trap, and nothing reads this name: the install image's LICENSE is untouched.
	foreach ($file in @(@{ Source = $LicenseFile; Name = 'LICENSE.txt' }, @{ Source = $ThirdPartyNoticesFile; Name = 'THIRD-PARTY-NOTICES.txt' }))
	{
		if (-not (Test-Path -LiteralPath $file.Source))
		{
			throw "'$($file.Source)' is not there, and a deployment that installs third-party code without its licence notice must not be published. Check out the whole repository."
		}
		Copy-Item -LiteralPath $file.Source -Destination (Join-Path $PayloadPath $file.Name)
	}

	$packs = Get-PayloadRuntimePack $PayloadPath
	if ($packs.Count -eq 0)
	{
		# -FrameworkDependent: the payload carries no .NET runtime, so there is no runtime of ours for a reader of
		# these notices to be told about. THIRD-PARTY-NOTICES.txt still names the two files, which is the one cost.
		Write-Host '   framework-dependent payload: no .NET runtime in it, so no runtime notices to publish' -ForegroundColor DarkGray
		return
	}

	foreach ($id in $packs.Keys)
	{
		if (-not $RuntimePackNotices.ContainsKey($id))
		{
			throw "The payload carries the .NET runtime pack $id, which this script does not know about. The deployment installs that runtime, so the pack's own third-party notice has to be published with it: add the pack to `$RuntimePackNotices in this script with the name its notice file is published under, or `$null where it carries none."
		}
	}

	# Asked once, not once per pack: reading it starts a dotnet msbuild evaluation of the client project.
	$packagesFolder = Get-NuGetPackagesFolder

	foreach ($id in $RuntimePackNotices.Keys)
	{
		if ($null -eq $RuntimePackNotices[$id])
		{
			continue
		}
		if (-not $packs.ContainsKey($id))
		{
			throw "The payload carries no file from the .NET runtime pack $id, which this script expects it to. If the client no longer needs that shared framework, remove the pack from `$RuntimePackNotices in this script; if it does, the payload is incomplete."
		}

		$source = Join-Path (Join-Path (Join-Path $packagesFolder $id) $packs[$id]) 'THIRD-PARTY-NOTICES.TXT'
		if (-not (Test-Path -LiteralPath $source))
		{
			throw "The .NET runtime pack $id carries no notice file at '$source'. The deployment installs that runtime, so its notice is published with it: find the file in the pack this publish used and correct the path in this script."
		}
		Copy-Item -LiteralPath $source -Destination (Join-Path $PayloadPath $RuntimePackNotices[$id])
	}
}

function Get-PayloadFingerprint
{
	<#
		A payload folder as a hashtable of relative path to SHA-256, with the manifests left out: the application
		manifest carries the version and a signature, so it differs between two builds of the same files whenever the
		signing is timestamped, and it is not what the version guard is about.
	#>
	param ([string] $Path)

	$root = (Resolve-Path -LiteralPath $Path).Path
	$fingerprint = @{}
	foreach ($file in Get-ChildItem -LiteralPath $root -File -Recurse)
	{
		if ($file.Extension -eq '.manifest')
		{
			continue
		}
		$relative = $file.FullName.Substring($root.Length).TrimStart('\')
		$fingerprint[$relative] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
	}
	return $fingerprint
}

function Get-PayloadDifference
{
	<#
		The files that are in one payload and not the other, or in both with different contents - so that the version
		guard can say what differs rather than only that something does.
	#>
	param
	(
		[hashtable] $Left,
		[hashtable] $Right
	)

	$names = @($Left.Keys) + @($Right.Keys)
	$different = @()
	foreach ($name in ($names | Sort-Object -Unique))
	{
		if (-not $Left.ContainsKey($name)) { $different += "$name (added)" }
		elseif (-not $Right.ContainsKey($name)) { $different += "$name (removed)" }
		elseif ($Left[$name] -ne $Right[$name]) { $different += "$name (changed)" }
	}
	return $different
}

function Join-DeploymentAddress
{
	<#
		The deployment provider address: where an installed client goes back to for updates. A URL is joined with a
		forward slash and a UNC or local path with a backslash, which is the shape ClickOnce expects of each.
	#>
	param
	(
		[string] $Base,
		[string] $Leaf
	)

	if ($Base -match '^[A-Za-z][A-Za-z0-9+.-]*://')
	{
		return ($Base.TrimEnd('/') + '/' + $Leaf)
	}
	return ($Base.TrimEnd('\') + '\' + $Leaf)
}

# ---------------------------------------------------------------------------------------------------------------------
# 1. What this run was asked for, and whether it can be done at all.
# ---------------------------------------------------------------------------------------------------------------------

Write-Step 'Check the arguments and the tools'

if ($Version -notmatch '^\d+\.\d+\.\d+\.\d+$')
{
	throw "-Version must be four numbers separated by dots, for example 4.0.0.1; '$Version' is not."
}

if ($DeploymentUrl.Trim() -eq '')
{
	throw '-DeploymentUrl must be the address the deployment will be copied to.'
}

if (($CertificateFile -ne '') -and ($CertificateThumbprint -ne ''))
{
	throw 'Give -CertificateFile or -CertificateThumbprint, not both.'
}

if (($CertificateFile -ne '') -and -not (Test-Path -LiteralPath $CertificateFile -PathType Leaf))
{
	throw "-CertificateFile '$CertificateFile' does not exist."
}

$signing = ($CertificateFile -ne '') -or ($CertificateThumbprint -ne '')
if (-not $signing)
{
	Write-Warning 'No certificate given: the manifests will be unsigned. ClickOnce will install them, with a blunter prompt and no publisher name.'
}

if ($OutputPath -eq '')
{
	$OutputPath = Join-Path $RepositoryRoot ('artifacts\clickonce\' + $Configuration.ToLowerInvariant())
}

if (-not (Get-Command 'dotnet' -ErrorAction SilentlyContinue))
{
	throw 'dotnet is not on the path. The .NET SDK that global.json pins is what builds the payload.'
}

# NOTE: nothing here checks which version of the tool is installed, and the version matters more than it looks: mage
# writes its own Launcher.exe into the payload, so a different version of the tool produces a different payload file
# and the version guard in step 4 then reports a difference that is the tool's and not the product's. 10.0.0 is the
# version this was built and tested with (installer/clickonce/README.md records it). There is no cheap check to add -
# the tool has no -version switch and prints no version banner, so the only source is parsing
# `dotnet tool list --global`, which says nothing about a tool installed from a local manifest. Pin the version in
# whatever provisions the build machine instead; if a mage upgrade ever surprises a publish, this is why.
if (-not (Get-Command 'dotnet-mage' -ErrorAction SilentlyContinue))
{
	throw 'dotnet-mage is not on the path. Install it with: dotnet tool install --global Microsoft.DotNet.Mage --version 10.0.0'
}

$versionFolderName = 'WindowsClient_' + ($Version -replace '\.', '_')
$applicationFilesPath = Join-Path $OutputPath $ApplicationFilesFolderName
$versionPath = Join-Path $applicationFilesPath $versionFolderName
$providerAddress = Join-DeploymentAddress $DeploymentUrl $DeploymentManifestName

Write-Host "   repository          $RepositoryRoot"
Write-Host "   output              $OutputPath"
Write-Host "   version folder      $ApplicationFilesFolderName\$versionFolderName"
Write-Host "   update address      $providerAddress"
Write-Host ("   payload             {0}" -f $(if ($FrameworkDependent) { 'framework-dependent' } else { 'self-contained' }))
Write-Host ("   manifests           {0}" -f $(if ($signing) { 'signed' } else { 'UNSIGNED' }))

# ---------------------------------------------------------------------------------------------------------------------
# 2. Build the whole deployment in a staging folder and move it into place at the end.
#
# Nothing writes the output folder until the last step, so a failure anywhere above - a build error, a certificate
# that cannot be read, a signing step that fails - leaves whatever is already published exactly as it was, instead of
# a half-written manifest set beside a payload that no longer matches it.
# ---------------------------------------------------------------------------------------------------------------------

Write-Step 'Publish the client'

$stagingPath = Join-Path $OutputPath '.staging'
if (Test-Path -LiteralPath $stagingPath)
{
	Remove-Item -LiteralPath $stagingPath -Recurse -Force
}
$stagingPayloadPath = Join-Path (Join-Path $stagingPath $ApplicationFilesFolderName) $versionFolderName
New-Item -ItemType Directory -Path $stagingPayloadPath -Force | Out-Null

$selfContainedArgument = '--self-contained'
if ($FrameworkDependent)
{
	$selfContainedArgument = '--no-self-contained'
}

# SatelliteResourceLanguages=en for the reason installer/image/InstallImage.csproj records: Dataphor has no localized
# resources of its own, and the thirteen language folders a publish otherwise brings are almost all Roslyn's.
Invoke-Tool 'dotnet' @(
	'publish', $ClientProject,
	'-c', $Configuration,
	'-r', $RuntimeIdentifier,
	$selfContainedArgument,
	'-p:SatelliteResourceLanguages=en',
	"-p:PublishDir=$stagingPayloadPath\"
)

# No debug symbols in a deployment, the same decision the install image records. They are a quarter of the payload's
# file count and nothing on a user's machine reads them.
Get-ChildItem -LiteralPath $stagingPayloadPath -File -Recurse -Filter '*.pdb' | Remove-Item -Force

# The application icon is a payload file in a ClickOnce deployment - it is what the Start-menu entry and the install
# prompt show - where in an ordinary build it is only compiled into the executable's resources.
Copy-Item -LiteralPath $ClientIcon -Destination $stagingPayloadPath

# The licence and the third-party licence notices, for the same reason: they are files on the user's machine or they
# are nowhere. See Copy-LicenceFilesToPayload.
#
# This changes what a payload contains, so the first publish after it needs a version number that has not been
# published before - or -Force. The version guard below compares payloads and refuses a changed one under a published
# version, which is correct and is what it is for.
Copy-LicenceFilesToPayload $stagingPayloadPath

# ---------------------------------------------------------------------------------------------------------------------
# 3. The two manifests.
#
# ClickOnce starts a managed entry point named in the application manifest, and a .NET apphost is a native program
# with no managed metadata, so the entry point is Microsoft's own Launcher.exe: -AddLauncher writes it into the
# payload with the program to start recorded in one of its Win32 resources (FILENAME), and the launcher starts that
# program. It is itself a .NET Framework 4.5 program, which costs nothing - ClickOnce is a .NET Framework feature, so
# a machine that can install a deployment at all has the runtime it needs. $Processor above says why both manifests
# are generated as msil rather than amd64.
# ---------------------------------------------------------------------------------------------------------------------

Write-Step 'Write the application manifest'

Invoke-Tool 'dotnet-mage' @('-AddLauncher', $EntryPointFileName, '-TargetDirectory', $stagingPayloadPath)

$applicationManifestPath = Join-Path $stagingPayloadPath $ApplicationManifestName
Invoke-Tool 'dotnet-mage' @(
	'-New', 'Application',
	'-ToFile', $applicationManifestPath,
	'-Name', $ProductName,
	'-Version', $Version,
	'-Processor', $Processor,
	'-FromDirectory', $stagingPayloadPath,
	'-IconFile', (Split-Path -Leaf $ClientIcon)
)

# The signing arguments both manifests take. -TrustLevel is deliberately absent: partial trust is gone, and
# dotnet-mage refuses the option outright ("Setting trust level is not supported on .NET Core"), which is the end of
# the legacy project's TargetZone and UseApplicationTrust settings.
$signArguments = @()
$signSecrets = @()
if ($CertificateFile -ne '')
{
	$signArguments += @('-CertFile', $CertificateFile)
	if ($CertificatePassword -ne $null)
	{
		$signSecrets += @('-Password', (ConvertFrom-SecureStringToPlainText $CertificatePassword))
	}
}
if ($CertificateThumbprint -ne '')
{
	$signArguments += @('-CertHash', $CertificateThumbprint)
}
if (($TimestampUrl -ne '') -and $signing)
{
	$signArguments += @('-TimeStampUri', $TimestampUrl)
}

if ($signing)
{
	Invoke-Tool 'dotnet-mage' (@('-Sign', $applicationManifestPath) + $signArguments) $signSecrets
}

# .deploy renaming happens after the application manifest is written and signed: the manifest records each file by
# its real name and its hash, and renaming changes neither. Manifests are never renamed - ClickOnce asks for them by
# the names the deployment manifest gives.
if ($MapFileExtensions)
{
	foreach ($file in Get-ChildItem -LiteralPath $stagingPayloadPath -File -Recurse)
	{
		if ($file.Extension -ne '.manifest')
		{
			Rename-Item -LiteralPath $file.FullName -NewName ($file.Name + '.deploy')
		}
	}
}

Write-Step 'Write the deployment manifest'

$deploymentManifestPath = Join-Path $stagingPath $DeploymentManifestName
$deploymentArguments = @(
	'-New', 'Deployment',
	'-ToFile', $deploymentManifestPath,
	'-Name', $ProductName,
	'-Version', $Version,
	'-Processor', $Processor,
	'-AppManifest', $applicationManifestPath,
	'-AppCodeBase', ("{0}/{1}/{2}" -f $ApplicationFilesFolderName, $versionFolderName, $ApplicationManifestName),
	'-ProviderURL', $providerAddress,
	'-IncludeProviderURL', 'true',
	'-Install', 'true',
	'-Publisher', $Publisher
)
if ($SupportUrl -ne '')
{
	$deploymentArguments += @('-SupportURL', $SupportUrl)
}
if ($MapFileExtensions)
{
	$deploymentArguments += @('-MapFileExtensions', 'true')
}

Invoke-Tool 'dotnet-mage' $deploymentArguments

if ($signing)
{
	Invoke-Tool 'dotnet-mage' (@('-Sign', $deploymentManifestPath) + $signArguments) $signSecrets
}

# ---------------------------------------------------------------------------------------------------------------------
# 4. Move it into the output folder.
#
# A version folder already there is replaced only when its payload is the same, so that re-running for one version is
# safe and republishing a *changed* payload under a version that has already been handed out is not: an installed
# client compares versions and nothing else, so it would never see the change. -Force is the deliberate override, for
# a version that has not left the build machine yet.
# ---------------------------------------------------------------------------------------------------------------------

Write-Step 'Move the deployment into place'

New-Item -ItemType Directory -Path $applicationFilesPath -Force | Out-Null

if (Test-Path -LiteralPath $versionPath)
{
	# @() so that a one-file difference is still an array: PowerShell unwraps a single-element array on return, and
	# under Set-StrictMode a string has no Count.
	$difference = @(Get-PayloadDifference (Get-PayloadFingerprint $versionPath) (Get-PayloadFingerprint $stagingPayloadPath))
	$fileWord = 'files'
	if ($difference.Count -eq 1)
	{
		$fileWord = 'file'
	}

	if ($difference.Count -eq 0)
	{
		Write-Host "   version $Version is already published with this payload; replacing its manifests only"
	}
	elseif ($Force)
	{
		Write-Warning ("Version {0} is already published with a payload differing in {1} {2}; -Force replaces it. Any client that already installed {0} will not see the change." -f $Version, $difference.Count, $fileWord)
	}
	else
	{
		# The staging folder goes even though this is a failure: a refusal here is an ordinary outcome rather than a
		# broken run, and the payload is a fifth of a gigabyte. What a person needs to decide is the file list, which
		# is in the message.
		Remove-Item -LiteralPath $stagingPath -Recurse -Force
		throw ("Version $Version is already published at '$versionPath' with a different payload. " +
			("It differs in {0} {1}: {2}{3}. " -f $difference.Count, $fileWord, (($difference | Select-Object -First 5) -join ', '), $(if ($difference.Count -gt 5) { ', ...' } else { '' })) +
			'Publish a higher version, or pass -Force if that version has not been handed out yet: a client that has it installed compares versions and nothing else, so it would never update.')
	}
	Remove-Item -LiteralPath $versionPath -Recurse -Force
}

Move-Item -LiteralPath $stagingPayloadPath -Destination $versionPath
Move-Item -LiteralPath $deploymentManifestPath -Destination (Join-Path $OutputPath $DeploymentManifestName) -Force
Remove-Item -LiteralPath $stagingPath -Recurse -Force

$files = Get-ChildItem -LiteralPath $versionPath -File -Recurse
$bytes = ($files | Measure-Object -Property Length -Sum).Sum

Write-Host ''
Write-Host ("Published {0} {1}: {2} files, {3:N1} MiB." -f $ProductName, $Version, $files.Count, ($bytes / 1MB)) -ForegroundColor Green
Write-Host ("Copy the contents of '{0}' to '{1}'." -f $OutputPath, $DeploymentUrl)
Write-Host ("Users install and update from {0}." -f $providerAddress)
if (-not $signing)
{
	Write-Host 'The manifests are unsigned.' -ForegroundColor Yellow
}

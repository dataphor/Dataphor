<#
.SYNOPSIS
	Installs, upgrades, repairs and uninstalls the Dataphor MSI on a throwaway machine and checks what each step left
	behind - including that a customer's instance data survives all four.

.DESCRIPTION
	Layer L8 of the WS3 test ladder (docs/modernization-plan.md): the half of the installer's behaviour that can only
	be seen by installing. The other half - the package's tables and the tree it carries - is InstallerPackageTest in
	tests/DAE.Server.Tests, which runs in the ordinary test suite and needs no elevation; nothing here repeats it.

	THIS SCRIPT CHANGES THE MACHINE IT RUNS ON. It registers and starts a Windows service, writes to %ProgramFiles%
	and %ProgramData%, adds a Windows Firewall rule and an event-log source, and creates and removes Start-menu
	shortcuts. Run it in Windows Sandbox (Dataphor.wsb beside this file) or on a virtual machine you are willing to
	throw away. Never on a machine that has a Dataphor installation you care about: step 1 installs over whatever is
	there, and the uninstall at the end removes it.

	Run -Validate first. It checks this script's own preconditions - an elevated session, the packages it was given,
	the sandbox configuration's mapped folder - prints the same numbered lines as a real run, and installs nothing.

.PARAMETER Msi
	The package under test. Installed in step 3, installed again as an upgrade in step 6, repaired in step 7 and
	uninstalled in step 8.

.PARAMETER PreviousMsi
	A package to install first, so that step 3 is an upgrade of it rather than a first install. Optional: without it
	the run starts from a machine with no Dataphor installed, which is the other case worth covering.

.PARAMETER LogDirectory
	Where to write the msiexec logs. The default is this session's temporary folder, deliberately not the folder the
	packages are in: the sandbox configuration maps that folder read-only.

.PARAMETER Validate
	Check preconditions, print them and exit. Changes nothing.

.PARAMETER FirewallDisabled
	Run the firewall-disabled scenario instead of the main sequence: stop the Windows Firewall service, install,
	and check that the install still succeeds and simply leaves no rule - which is what IgnoreFailure="yes" on the
	firewall exception in installer/msi/Service.wxs is for. It stops a machine's firewall service and uninstalls
	afterwards, so it belongs in a sandbox and nowhere else.

.EXAMPLE
	.\Test-Installer.ps1 -Msi C:\Dataphor\Dataphor.msi -Validate

.EXAMPLE
	.\Test-Installer.ps1 -Msi C:\Dataphor\Dataphor.msi -PreviousMsi C:\Dataphor\Dataphor-previous.msi

.NOTES
	Windows PowerShell 5.1, which is what a clean Windows Sandbox has: no ternary, null-coalescing or pipeline chain
	operators here.
#>
[CmdletBinding()]
param
(
	[Parameter(Mandatory = $true)]
	[string] $Msi,

	[string] $PreviousMsi,

	[string] $LogDirectory = $env:TEMP,

	[switch] $Validate,

	[switch] $FirewallDisabled
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

# ---------------------------------------------------------------------------------------------------------------------
# What the package is expected to have written. Every one of these is the other half of a declaration in
# installer/msi/*.wxs or of a constant in src/hosts/Host/ServiceUtility.cs, and the comment says which - so that a
# check that starts failing can be read against the thing it is checking rather than guessed at.
# ---------------------------------------------------------------------------------------------------------------------

# installer/msi/Package.wxs: ProgramFiles64Folder\Alphora\Dataphor 4, with bin, Libraries and docs under it.
$InstallFolder = Join-Path $env:ProgramFiles 'Alphora\Dataphor 4'
$InstalledFolders = @('bin', 'Libraries', 'docs')

# installer/msi/Files.wxs: the product's licence and the third-party licence notices, at the root of the install
# folder. They are the Server feature's, which cannot be deselected, so an install of any shape has all four: most
# of the licences involved require their notice to accompany the binaries.
$InstalledRootFiles = @('LICENSE', 'THIRD-PARTY-NOTICES.txt', 'THIRD-PARTY-NOTICES-dotnet-runtime.txt', 'THIRD-PARTY-NOTICES-aspnetcore-runtime.txt')

# installer/msi/Files.wxs: the one machine-wide value a deployment script can read.
$InstallFolderKey = 'HKLM:\Software\Alphora\Dataphor\4'
$InstallFolderValueName = 'InstallFolder'

# src/hosts/Host/ServiceUtility.cs (GetServiceName, ServiceDescriptionText) and installer/msi/Service.wxs.
$ServiceName = 'Alphora Dataphor (Dataphor)'
$ServiceDescription = 'Provides platform services for Dataphor applications.'
$ServiceKey = "HKLM:\SYSTEM\CurrentControlSet\Services\$ServiceName"
$ServiceWin32OwnProcess = 16
$ServiceAutoStart = 2

# installer/msi/Service.wxs: one program rule for the service executable, covering both the listener and the
# instance port, because one process serves both.
$FirewallRuleName = 'Dataphor Server'

# installer/msi/Service.wxs, against Engine.ServerSourceName and Engine.ServerLogName.
$EventSourceName = 'Dataphor Server'
$EventLogName = 'Dataphor'
$EventSourceKey = "HKLM:\SYSTEM\CurrentControlSet\Services\EventLog\$EventLogName\$EventSourceName"

# installer/msi/Package.wxs and Files.wxs: the Start-menu folder and its four shortcuts.
$StartMenuFolder = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\Alphora Dataphor 4'
$StartMenuShortcuts =
	@(
		'Service Configuration Utility.lnk',
		'Dataphoria.lnk',
		'Dataphor Windows Client.lnk',
		'Dataphor Documentation.lnk'
	)

# src/engine/Server/Server/InstanceManager.cs and ServerConfiguration.DefaultInstance: where the machine's instance
# list and the default instance's own data live. The package writes none of this - the first start of the service
# creates it - and that is exactly why it must still be there after the uninstall.
$InstanceName = 'Dataphor'
$InstanceRoot = Join-Path $env:ProgramData 'Alphora\Dataphor\4\Instances'
$InstanceConfigurationFile = Join-Path $InstanceRoot 'ServerConfigurations.config'
$InstanceFolder = Join-Path $InstanceRoot $InstanceName
$CatalogFile = Join-Path $InstanceFolder 'Catalog\DAECatalog.sqlite'

# The sentinel stands for a customer's data. It goes in the instance's own folder, which is the folder the promise
# "instance data is never removed on upgrade or uninstall" is about - deliberately not in Log\, whose files the
# server rolls, and not in a library directory, where a running server rewrites .d4l files and creates folders.
$SentinelFile = Join-Path $InstanceFolder 'installer-test-sentinel.txt'
$SentinelText = 'Written by tools/installer-test/Test-Installer.ps1. Its survival is what this run is about.'

# The product's own name in Add/Remove Programs, for the one-entry-not-two check after an upgrade.
$ProductName = 'Dataphor'

<#
	Which installed entries named Dataphor are this package's.

	3.1's MSI uses the same display name and the same upgrade code - that shared code is why installer/msi/Package.wxs
	writes its version range out by hand instead of using <MajorUpgrade/> - so a machine with a 3.x installation has an
	Add/Remove Programs entry called Dataphor that this package must leave entirely alone. Measured 2026-12-01 on the
	development machine: "Dataphor" 3.1.5779 by Alphora, in the 32-bit registry view. Telling ours from that one by
	version is what keeps "one entry, not two" and "no entry after the uninstall" from being answered by a 3.x
	installation; the 3.x entries are recorded before anything is installed and checked again at the end.
#>
$ProductVersionPrefix = '4.'

$SandboxConfigurationFile = Join-Path $PSScriptRoot 'Dataphor.wsb'

# ---------------------------------------------------------------------------------------------------------------------
# Reporting. One numbered line per check, a non-zero exit code if any of them failed, and nothing that needs reading
# between the lines: this is meant to be a release-gate step as much as something a person watches.
# ---------------------------------------------------------------------------------------------------------------------

$script:CheckCount = 0
$script:FailureCount = 0

# The Dataphor entries in Add/Remove Programs that are not this package's, as they were before anything was installed:
# a 3.x installation, which every step must leave alone. See $ProductVersionPrefix.
$script:OtherProductsAtStart = @()

function Write-Step
{
	param ([string] $Title)

	Write-Host ''
	Write-Host "== $Title" -ForegroundColor Cyan
}

function Test-Check
{
	param
	(
		[string] $What,
		[bool] $Condition,
		[string] $Detail = ''
	)

	$script:CheckCount++
	if ($Condition)
	{
		Write-Host ("{0,3}. PASS  {1}" -f $script:CheckCount, $What)
	}
	else
	{
		$script:FailureCount++
		$line = "{0,3}. FAIL  {1}" -f $script:CheckCount, $What
		if ($Detail -ne '')
		{
			$line = "$line`n            $Detail"
		}
		Write-Host $line -ForegroundColor Red
	}
}

function Test-Equality
{
	param
	(
		[string] $What,
		$Expected,
		$Actual
	)

	Test-Check $What ([string]$Expected -eq [string]$Actual) "expected '$Expected', found '$Actual'"
}

function Exit-WithSummary
{
	Write-Host ''
	if ($script:FailureCount -eq 0)
	{
		Write-Host ("All {0} checks passed." -f $script:CheckCount) -ForegroundColor Green
		exit 0
	}

	Write-Host ("{0} of {1} checks FAILED." -f $script:FailureCount, $script:CheckCount) -ForegroundColor Red
	exit 1
}

# ---------------------------------------------------------------------------------------------------------------------
# Machine state, read back
# ---------------------------------------------------------------------------------------------------------------------

<#
	Whether a previous package was named.

	A function rather than $PSBoundParameters at each site, because $PSBoundParameters inside a function is that
	function's own bound parameters and not the script's - which reads as "no -PreviousMsi" wherever it is tested from
	inside one, and silently skips step 1 and its precondition.
#>
function Test-PreviousMsiGiven
{
	return -not [String]::IsNullOrEmpty($PreviousMsi)
}

<#
	Runs a native program with its standard error folded into its output, and returns both the output and the exit code.

	The preference is lowered around the call deliberately. In Windows PowerShell 5.1, redirecting a native command's
	standard error inside PowerShell wraps each line in an ErrorRecord (NativeCommandError), and with
	$ErrorActionPreference = 'Stop' that terminates the script - so a program that merely printed a warning would stop
	a run whose whole job is to report what it found and carry on. The exit code is what every check here reads.
#>
function Invoke-Native
{
	param
	(
		[string] $FilePath,
		[string[]] $Arguments
	)

	$previous = $ErrorActionPreference
	$ErrorActionPreference = 'Continue'
	try
	{
		$output = & $FilePath @Arguments 2>&1 | Out-String
		return @{ ExitCode = $LASTEXITCODE; Output = $output }
	}
	finally
	{
		$ErrorActionPreference = $previous
	}
}

function Test-Elevated
{
	$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
	return (New-Object Security.Principal.WindowsPrincipal($identity)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-RegistryValue
{
	param
	(
		[string] $Key,
		[string] $Name
	)

	if (-not (Test-Path -LiteralPath $Key))
	{
		return $null
	}

	$item = Get-ItemProperty -LiteralPath $Key -Name $Name -ErrorAction SilentlyContinue
	if ($null -eq $item)
	{
		return $null
	}
	return $item.$Name
}

<#
	The installed product entries for this product name, from both registry views.

	Both views, because an entry's view is a property of the installer rather than of this package: a 64-bit
	per-machine MSI writes under the 64-bit view, and reading only one view is how "one entry, not two" gets a false
	pass after an upgrade that left a 32-bit entry behind.
#>
function Get-InstalledProductEntries
{
	$keys =
		@(
			'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall',
			'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall'
		)

	$result = @()
	foreach ($key in $keys)
	{
		if (-not (Test-Path -LiteralPath $key))
		{
			continue
		}

		foreach ($entry in Get-ChildItem -LiteralPath $key)
		{
			$properties = Get-ItemProperty -LiteralPath $entry.PSPath -ErrorAction SilentlyContinue
			if ($null -eq $properties)
			{
				continue
			}
			if ($properties.PSObject.Properties.Name -notcontains 'DisplayName')
			{
				continue
			}
			if ($properties.DisplayName -eq $ProductName)
			{
				$result += $properties
			}
		}
	}
	return $result
}

<#
	The installed entries that are this package's: those whose version is a 4.x one. See $ProductVersionPrefix.
#>
function Get-OurProductEntries
{
	return @(Get-InstalledProductEntries | Where-Object { [string]$_.DisplayVersion -like "$ProductVersionPrefix*" })
}

<#
	The installed entries named Dataphor that are not this package's - a 3.x installation, which every step of this run
	must leave exactly as it found it. Reported as "<version> (<product code>)" so that the set can be compared.
#>
function Get-OtherProductDescriptions
{
	return @(Get-InstalledProductEntries | Where-Object { -not ([string]$_.DisplayVersion -like "$ProductVersionPrefix*") } | ForEach-Object { "$($_.DisplayVersion) ($($_.PSChildName))" } | Sort-Object)
}

<#
	The firewall rule's display name, or $null.

	Get-NetFirewallRule is the readable way and is what a current Windows has; netsh is the fallback, because a
	Windows Sandbox image or a Server Core installation can be missing the NetSecurity module, and a run that cannot
	read the firewall at all should say so rather than report a missing rule.
#>
function Get-FirewallRuleState
{
	param ([string] $DisplayName)

	if ($null -ne (Get-Command -Name Get-NetFirewallRule -ErrorAction SilentlyContinue))
	{
		# A rule that is not there and a firewall that cannot be read have to be told apart, or an unreadable firewall
		# reads as "the rule was removed" and passes the uninstall check. Measured 2026-12-01: Get-NetFirewallRule in
		# an unelevated session fails with "Access is denied" rather than returning nothing, which is exactly that trap.
		$rule = $null
		try
		{
			$rule = Get-NetFirewallRule -DisplayName $DisplayName -ErrorAction Stop
		}
		catch [Microsoft.Management.Infrastructure.CimException]
		{
			# "No MSFT_NetFirewallRule objects found" is how this cmdlet says the rule is not there.
			if ($_.Exception.Message -notmatch 'No MSFT_NetFirewallRule objects found')
			{
				return @{ Readable = $false; Present = $false; Program = $null }
			}
		}

		if ($null -eq $rule)
		{
			return @{ Readable = $true; Present = $false; Program = $null }
		}

		$program = $null
		$filter = $rule | Get-NetFirewallApplicationFilter -ErrorAction SilentlyContinue
		if ($null -ne $filter)
		{
			$program = $filter.Program
		}
		return @{ Readable = $true; Present = $true; Program = $program }
	}

	$netsh = Invoke-Native 'netsh.exe' @('advfirewall', 'firewall', 'show', 'rule', "name=$DisplayName", 'verbose')
	if ($netsh.ExitCode -ne 0)
	{
		# netsh answers "No rules match the specified criteria" with a non-zero code as well as refusing to read, so
		# this branch cannot tell the two apart; a rule that should be there and is not then shows up as a failed check
		# rather than as an unreadable firewall.
		return @{ Readable = $true; Present = $false; Program = $null }
	}
	$program = $null
	foreach ($line in ($netsh.Output -split "`r?`n"))
	{
		if ($line -match '^\s*Program:\s*(.+?)\s*$')
		{
			$program = $Matches[1]
		}
	}
	return @{ Readable = $true; Present = $true; Program = $program }
}

# ---------------------------------------------------------------------------------------------------------------------
# msiexec
# ---------------------------------------------------------------------------------------------------------------------

<#
	Runs msiexec quietly with a verbose log and returns its exit code.

	The log path is printed whether or not the step succeeded: an installer's exit code alone says almost nothing, and
	the verbose log is where the failing action is named.
#>
function Invoke-Msiexec
{
	param
	(
		[string] $What,
		[string[]] $Arguments
	)

	$logPath = Join-Path $LogDirectory ("installer-test-{0}-{1:yyyyMMdd-HHmmss}.log" -f $What, (Get-Date))

	# Quoted here, and not left to Start-Process. Measured 2026-12-01: -ArgumentList joins an array with spaces and
	# quotes nothing, so an argument containing one arrives at msiexec as two - a package under C:\Program Files, or
	# the %TEMP% of a user whose profile name has a space in it, which is what $LogDirectory defaults to. Only the
	# arguments that need it are quoted, so the line printed below stays one a person can paste.
	$all = @()
	foreach ($argument in ($Arguments + @('/qn', '/l*v', $logPath)))
	{
		if ($argument -match '\s')
		{
			$all += '"{0}"' -f $argument
		}
		else
		{
			$all += $argument
		}
	}
	Write-Host "   msiexec $($all -join ' ')"
	$process = Start-Process -FilePath 'msiexec.exe' -ArgumentList $all -Wait -PassThru
	Write-Host "   exit code $($process.ExitCode); log: $logPath"
	return $process.ExitCode
}

function Test-MsiexecSucceeded
{
	param
	(
		[string] $What,
		[int] $ExitCode,
		[string] $LogHint
	)

	# 3010 is ERROR_SUCCESS_REBOOT_REQUIRED: the step did what it was asked, so it counts as success here and is a
	# finding of its own below rather than a second failure for the same thing.
	Test-Check "$What returned success" (($ExitCode -eq 0) -or ($ExitCode -eq 3010)) "msiexec returned $ExitCode; the log says why ($LogHint)"
	if ($ExitCode -eq 3010)
	{
		Test-Check "$What needed no reboot" $false 'msiexec returned 3010 (reboot required); nothing this package installs should need one'
	}
}

# ---------------------------------------------------------------------------------------------------------------------
# Preconditions
# ---------------------------------------------------------------------------------------------------------------------

function Test-Preconditions
{
	Write-Step 'Preconditions'

	Test-Check 'the session is elevated' (Test-Elevated) 'installing, registering a service and writing to %ProgramFiles% all need an elevated session; start PowerShell as Administrator'
	Test-Check "the package under test exists: $Msi" (Test-Path -LiteralPath $Msi -PathType Leaf)
	if (Test-PreviousMsiGiven)
	{
		Test-Check "the previous package exists: $PreviousMsi" (Test-Path -LiteralPath $PreviousMsi -PathType Leaf)
	}
	else
	{
		Write-Host '      (no -PreviousMsi: step 1 is skipped and step 3 is a first install)'
	}

	Test-Check "the log folder exists and is writable: $LogDirectory" (Test-LogDirectoryWritable)
	Test-Check 'msiexec.exe is on the path' ($null -ne (Get-Command -Name msiexec.exe -ErrorAction SilentlyContinue))

	Show-SandboxConfiguration

	# @() because a function returning a one-element array returns the element, and Count on a bare string is not a
	# property Set-StrictMode allows.
	$script:OtherProductsAtStart = @(Get-OtherProductDescriptions)
	if ($script:OtherProductsAtStart.Count -gt 0)
	{
		Write-Host ("      a Dataphor installation that is not this package's is here and must survive every step: {0}" -f ($script:OtherProductsAtStart -join ', ')) -ForegroundColor Yellow
	}
	$ours = @(Get-OurProductEntries)
	if ($ours.Count -gt 0)
	{
		Write-Host ("      note: a {0}x Dataphor is already installed ({1}); step 3 installs over it and step 8 removes it" -f $ProductVersionPrefix, (($ours | ForEach-Object { $_.DisplayVersion }) -join ', ')) -ForegroundColor Yellow
	}

	<#
		A service already holding the name is a precondition rather than something to discover in step 3b, because the
		package's answer to it is to install no service at all. installer/msi/Service.wxs drops the service feature to
		level 0 where one does - its condition is DATAPHORSERVICEFOUND AND NOT DATAPHOR4FOUND AND NOT Installed - on
		the rule that this package never takes over a registration it did not make. A first install on such a machine
		then correctly installs no bin\DAEService.exe, registers no service and adds no firewall rule, and steps 3b
		to 7 would report a dozen failures for designed behaviour.

		A 3.x installation is the case that matters, and it is not hypothetical: it registers this very name, and the
		README sends the 3.x side-by-side question to a virtual machine, which is exactly a machine where this
		happens. Our own 4.x installation is a different matter and no bar: the Upgrade element sets DATAPHOR4FOUND,
		so step 3 installs over it as an upgrade and the feature stays.
	#>
	$serviceHoldingTheName = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
	$nameIsOursToTake = (($null -eq $serviceHoldingTheName) -or ($ours.Count -gt 0))
	$whatToDo = 'installer/msi/Service.wxs drops the service feature to level 0 where a service of that name already exists, so a first install here would register nothing - correctly - and every service check of the main sequence would then fail for that reason rather than for a defect. Remove that service (typically a 3.x installation) and try again, or use -Validate only.'
	Test-Check "no service outside this package holds the name $ServiceName" $nameIsOursToTake $whatToDo
}

function Test-LogDirectoryWritable
{
	try
	{
		if (-not (Test-Path -LiteralPath $LogDirectory))
		{
			New-Item -ItemType Directory -Path $LogDirectory -Force | Out-Null
		}
		$probe = Join-Path $LogDirectory ("installer-test-probe-{0}.tmp" -f [Guid]::NewGuid().ToString('N'))
		Set-Content -LiteralPath $probe -Value 'probe' -Encoding utf8
		Remove-Item -LiteralPath $probe -Force
		return $true
	}
	catch
	{
		return $false
	}
}

<#
	The sandbox configuration beside this script: that it is well-formed XML, and where it maps.

	Only the XML is a check; the rest is reported. A MappedFolder's HostFolder is a path on the *host* that starts the
	sandbox, and this script runs on the machine under test - inside the sandbox, where that path does not exist, or on
	a throwaway virtual machine, which the README does not ask for a copy of this configuration at all. Measured
	2026-12-01: as failing checks, the absent host folder and the absent configuration each turned both of the
	documented runs into "Preconditions failed; nothing was installed", because preconditions gate the whole run.

	The host folder is a literal path in the configuration rather than one built from an environment variable, because
	Windows Sandbox's own support for variables in HostFolder varies by Windows build; the README says to create it and
	what to put in it, and the line below says so again where this does run on a host.
#>
function Show-SandboxConfiguration
{
	if (-not (Test-Path -LiteralPath $SandboxConfigurationFile -PathType Leaf))
	{
		Write-Host "      (no Dataphor.wsb beside this script, which a virtual-machine run does not need: a sandbox run reads it on the host)"
		return
	}

	$document = $null
	try
	{
		$document = [xml](Get-Content -LiteralPath $SandboxConfigurationFile -Raw)
	}
	catch
	{
		Test-Check 'the sandbox configuration is well-formed XML' $false $_.Exception.Message
		return
	}
	Test-Check 'the sandbox configuration is well-formed XML' $true

	$folders = @($document.Configuration.MappedFolders.MappedFolder)
	Test-Check 'the sandbox configuration maps at least one host folder' ($folders.Count -gt 0)
	foreach ($folder in $folders)
	{
		if ($null -eq $folder)
		{
			continue
		}
		$hostFolder = [Environment]::ExpandEnvironmentVariables($folder.HostFolder)
		if (Test-Path -LiteralPath $hostFolder -PathType Container)
		{
			Write-Host ("      the sandbox configuration maps {0} to {1}, and that folder is on this machine" -f $hostFolder, $folder.SandboxFolder)
		}
		else
		{
			Write-Host ("      the sandbox configuration maps {0} to {1}, and {0} is not on this machine - which is how it looks from inside the sandbox, and on a host that has not prepared it yet. To start a sandbox: create it on the host and copy this script, Dataphor.wsb and the MSIs into it." -f $hostFolder, $folder.SandboxFolder)
		}
	}
}

# ---------------------------------------------------------------------------------------------------------------------
# The steps
# ---------------------------------------------------------------------------------------------------------------------

<#
	Step 2: make the instance exist, then plant the sentinel in it.

	The package creates no instance - installer/msi/Service.wxs says why - so the instance folder appears on the first
	start of the service. With -PreviousMsi that start has already happened in step 1; without it there is nothing
	installed yet, and the sentinel is planted into the folder directly. Either way the sentinel is in place before
	the package under test is installed, which is what makes steps 6 and 8 mean anything.
#>
function New-Sentinel
{
	Write-Step 'Step 2: a sentinel standing for a customer''s instance data'

	if (Test-Path -LiteralPath $InstanceFolder -PathType Container)
	{
		Write-Host "   the instance folder is already there: $InstanceFolder"
	}
	else
	{
		Write-Host "   creating the instance folder, which no installed server has created yet: $InstanceFolder"
		New-Item -ItemType Directory -Path $InstanceFolder -Force | Out-Null
	}

	Set-Content -LiteralPath $SentinelFile -Value $SentinelText -Encoding utf8
	Test-Check "the sentinel is in place: $SentinelFile" (Test-Path -LiteralPath $SentinelFile -PathType Leaf)
}

<#
	That a Dataphor installation this package did not make is still there, unchanged.

	This is the plan's "a customer's working 3.x server is left alone" requirement, checked rather than assumed: the
	two share an upgrade code, so an Upgrade range that reached below 4.0.0.0 would remove the 3.x product here, and
	the symptom would be exactly this set shrinking.
#>
function Test-OtherProductsUntouched
{
	param ([string] $After)

	if ($script:OtherProductsAtStart.Count -eq 0)
	{
		return
	}

	$now = @(Get-OtherProductDescriptions)
	Test-Equality "the Dataphor installation this package did not make survived the $After" ($script:OtherProductsAtStart -join ', ') ($now -join ', ')
}

function Test-Sentinel
{
	param ([string] $After)

	$present = Test-Path -LiteralPath $SentinelFile -PathType Leaf
	Test-Check "the sentinel survived the $After" $present "$SentinelFile is gone: the installer removed data it must never touch"
	if ($present)
	{
		Test-Equality "the sentinel's content survived the $After" $SentinelText ((Get-Content -LiteralPath $SentinelFile -Raw).Trim())
	}
}

function Test-InstalledFiles
{
	Write-Step 'Step 3a: the installed tree and the registry value'

	Test-Check "the install folder is there: $InstallFolder" (Test-Path -LiteralPath $InstallFolder -PathType Container)
	foreach ($folder in $InstalledFolders)
	{
		$path = Join-Path $InstallFolder $folder
		Test-Check "the install folder holds $folder\" (Test-Path -LiteralPath $path -PathType Container)
	}
	foreach ($file in $InstalledRootFiles)
	{
		Test-Check "the install folder holds $file" (Test-Path -LiteralPath (Join-Path $InstallFolder $file) -PathType Leaf)
	}

	# The seven shipped programs. The self-contained runtime (plan decision D10) is the whole point of the sandbox
	# run: a machine with no .NET installed has to be able to run these. createdump.exe comes with that runtime and
	# is not one of ours, so it is not listed.
	foreach ($program in @('DAEServer.exe', 'DAEService.exe', 'D4Runner.exe', 'dataphor.exe', 'DAEConfigUtil.exe', 'Dataphoria.exe', 'WindowsClient.exe'))
	{
		Test-Check "the install folder holds bin\$program" (Test-Path -LiteralPath (Join-Path $InstallFolder "bin\$program") -PathType Leaf)
	}

	# installer/msi/Files.wxs writes [INSTALLFOLDER], which Windows Installer formats with a trailing separator.
	$recorded = Get-RegistryValue $InstallFolderKey $InstallFolderValueName
	$trimmed = $null
	if ($null -ne $recorded)
	{
		$trimmed = $recorded.TrimEnd('\')
	}
	Test-Equality "$InstallFolderKey\$InstallFolderValueName names the install folder" $InstallFolder $trimmed
}

function Test-ServiceRegistration
{
	Write-Step 'Step 3b: the Windows service registration'

	$service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
	Test-Check "the service is registered: $ServiceName" ($null -ne $service)
	if ($null -eq $service)
	{
		return
	}

	Test-Equality 'the service display name' $ServiceName $service.DisplayName
	Test-Equality 'the service description' $ServiceDescription (Get-RegistryValue $ServiceKey 'Description')
	Test-Equality 'the service type is own process' $ServiceWin32OwnProcess (Get-RegistryValue $ServiceKey 'Type')
	Test-Equality 'the service start type is automatic' $ServiceAutoStart (Get-RegistryValue $ServiceKey 'Start')

	# A null ObjectName is LocalSystem, which is what ServiceUtility registers (it passes a null service start name to
	# CreateService). Windows Installer may also write the name out, so both spellings are accepted and nothing else is.
	$account = Get-RegistryValue $ServiceKey 'ObjectName'
	Test-Check 'the service runs as LocalSystem' (($null -eq $account) -or ($account -eq 'LocalSystem')) "ObjectName is '$account'"

	<#
		THE CHECK installer-service-and-firewall COULD NOT MAKE. Windows Installer builds the registered image path
		itself, from the key path of the component the ServiceInstall row belongs to plus that row's Arguments column,
		and documents nothing about quoting it. An unquoted path with arguments is split at the first space - and the
		default install folder has two - which is also the "unquoted service path" weakness security scanners flag.
		ServiceUtility writes it quoted; this is where the installer's own version is read on a real machine.

		If it comes back unquoted there is nothing to correct in installer/msi/Service.wxs, because Windows Installer
		offers no image-path attribute: that is a ticket, not an edit.
	#>
	$expectedImagePath = '"{0}" -name "{1}"' -f (Join-Path $InstallFolder 'bin\DAEService.exe'), $InstanceName
	Test-Equality 'the registered image path is quoted, with the instance argument' $expectedImagePath (Get-RegistryValue $ServiceKey 'ImagePath')
}

function Test-FirewallRule
{
	param ([bool] $ExpectPresent)

	Write-Step 'Step 3c: the firewall exception'

	$state = Get-FirewallRuleState $FirewallRuleName
	if (-not $state.Readable)
	{
		Test-Check 'the Windows Firewall rules can be read' $false 'neither Get-NetFirewallRule nor netsh could read them, so nothing about the rule was checked'
		return
	}

	if (-not $ExpectPresent)
	{
		Test-Check "no firewall rule was added: $FirewallRuleName" (-not $state.Present) 'the firewall service was stopped, so the install was expected to skip the rule rather than add one'
		return
	}

	Test-Check "the firewall rule is there: $FirewallRuleName" $state.Present
	if ($state.Present -and ($null -ne $state.Program))
	{
		Test-Equality 'the firewall rule covers the service program' (Join-Path $InstallFolder 'bin\DAEService.exe') $state.Program
	}
}

function Test-EventLogSource
{
	Write-Step 'Step 3d: the Windows event-log source'

	Test-Check "the event-log source is registered: $EventLogName\$EventSourceName" (Test-Path -LiteralPath $EventSourceKey)
	$messageFile = Get-RegistryValue $EventSourceKey 'EventMessageFile'
	Test-Equality 'the source names the shipped message table' (Join-Path $InstallFolder 'bin\System.Diagnostics.EventLog.Messages.dll') $messageFile
}

function Test-StartMenu
{
	Write-Step 'Step 3e: the Start-menu folder'

	Test-Check "the Start-menu folder is there: $StartMenuFolder" (Test-Path -LiteralPath $StartMenuFolder -PathType Container)
	foreach ($shortcut in $StartMenuShortcuts)
	{
		Test-Check "the Start menu holds $shortcut" (Test-Path -LiteralPath (Join-Path $StartMenuFolder $shortcut) -PathType Leaf)
	}
}

<#
	Step 4: the service running, and a client reaching it over the network.

	The connection is the point. A file-copy check says nothing about whether the service can serve: this goes through
	the shipped command-line program, over TCP, to the listener and then to the instance's own endpoint - so it
	exercises the service, its ports, the firewall rule and the CoreWCF hosting at once. It is also the proof that the
	self-contained publish works, since a Windows Sandbox has no .NET installed.
#>
function Test-ServiceRunsAndServes
{
	Write-Step 'Step 4: the service is running and answers a client over the network'

	$service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
	if ($null -eq $service)
	{
		Test-Check 'the service is running' $false 'the service is not registered at all'
		return
	}

	if ($service.Status -ne 'Running')
	{
		# ServiceControl Start="install" starts it and waits, so a stopped service here is already a finding - but the
		# rest of this step is worth attempting, so it is started before going on.
		Test-Check 'the install left the service running' $false "its status is $($service.Status)"
		Start-Service -Name $ServiceName
		$service.WaitForStatus('Running', [TimeSpan]::FromSeconds(120))
	}
	else
	{
		Test-Check 'the install left the service running' $true
	}

	$dataphor = Join-Path $InstallFolder 'bin\dataphor.exe'
	$evaluation = Invoke-Native $dataphor @('d4', 'eval', '1+1', '--host', 'localhost', '--instance', $InstanceName)
	Write-Host "   dataphor d4 eval ""1+1"" --host localhost --instance $InstanceName -> exit $($evaluation.ExitCode)"
	Write-Host ($evaluation.Output.TrimEnd())
	Test-Check 'a client evaluated a D4 expression against the installed service over the network' (($evaluation.ExitCode -eq 0) -and ($evaluation.Output -match '\b2\b'))

	Test-EventLogRenders
}

<#
	The event log, and the one thing that can go wrong with an installer-created source: a source whose message table
	has no entry for an event's id shows "The description for Event ID ... cannot be found" instead of the text.

	Both the server and the host's logging provider write event id 0, and installer-service-and-firewall measured that
	%SystemRoot%\System32\EventCreate.exe - the usual installer choice - fails for id 0, which is why the package names
	the shipped System.Diagnostics.EventLog.Messages.dll instead. The service start above is what writes the entries:
	DataphorHost logs its lifecycle lines through the event log when it runs as a service and the source exists.
#>
function Test-EventLogRenders
{
	$events = @()
	try
	{
		# @() because Get-WinEvent returns a bare object for a one-entry log, where Count would read as that object's
		# own rather than as one event.
		$events = @(Get-WinEvent -LogName $EventLogName -MaxEvents 20 -ErrorAction Stop)
	}
	catch
	{
		Test-Check "the $EventLogName event log has entries from the service start" $false $_.Exception.Message
		return
	}

	Test-Check "the $EventLogName event log has entries from the service start" ($events.Count -gt 0)
	if ($events.Count -eq 0)
	{
		return
	}

	$unrendered = @($events | Where-Object { ($null -eq $_.Message) -or ($_.Message -match 'description for Event ID') })
	Test-Check 'every entry renders its own text rather than "The description for Event ID ... cannot be found"' ($unrendered.Count -eq 0) "$($unrendered.Count) of $($events.Count) entries did not render"
}

function Test-Instance
{
	Write-Step 'Step 5: the instance the first service start created'

	Test-Check "the machine's instance list is there: $InstanceConfigurationFile" (Test-Path -LiteralPath $InstanceConfigurationFile -PathType Leaf)
	if (Test-Path -LiteralPath $InstanceConfigurationFile -PathType Leaf)
	{
		$configuration = Get-Content -LiteralPath $InstanceConfigurationFile -Raw
		Test-Check "the instance list carries the $InstanceName instance" ($configuration -match [Regex]::Escape($InstanceName))

		# ServerConfiguration.DefaultInstance gives a new instance <install>\Libraries as its library directory, which
		# is what makes the shipped libraries loadable without any configuration by hand.
		$libraries = Join-Path $InstallFolder 'Libraries'
		Test-Check "the instance's library directory is $libraries" ($configuration -match [Regex]::Escape($libraries))
	}

	Test-Check "the instance's catalog is there: $CatalogFile" (Test-Path -LiteralPath $CatalogFile -PathType Leaf)
}

function Test-Upgrade
{
	Write-Step 'Step 6: installing the package again, as an upgrade'

	$exitCode = Invoke-Msiexec 'upgrade' @('/i', $Msi)
	Test-MsiexecSucceeded 'the upgrade' $exitCode 'see the log path above'

	# The Upgrade element in installer/msi/Package.wxs includes the current version in its range so that reinstalling
	# one build over another behaves as an upgrade; without that, two entries appear in Add/Remove Programs for one
	# installed folder, each with its own product code.
	$entries = @(Get-OurProductEntries)
	Test-Check "Add/Remove Programs holds one ${ProductVersionPrefix}x $ProductName entry, not two" ($entries.Count -eq 1) "it holds $($entries.Count): $(($entries | ForEach-Object { $_.DisplayVersion }) -join ', ')"
	if ($entries.Count -ge 1)
	{
		Write-Host "   installed version: $($entries[0].DisplayVersion)"
	}
	Test-OtherProductsUntouched 'upgrade'

	$service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
	Test-Check 'the service is still registered after the upgrade' ($null -ne $service)
	if ($null -ne $service)
	{
		Test-Equality 'the service is running after the upgrade' 'Running' $service.Status
	}

	Test-Sentinel 'upgrade'
}

<#
	Step 7: a repair.

	Neither the ServiceInstall table's documentation nor InstallServices' says whether reconfiguring an
	already-registered service succeeds or fails, and the row is Vital, so a failure there fails the repair - which
	matters because Windows Installer's own resiliency can start a repair with nobody asking for one. This is the
	cheapest place to find out.
#>
function Test-Repair
{
	Write-Step 'Step 7: repairing the installation'

	$exitCode = Invoke-Msiexec 'repair' @('/fa', $Msi)
	Test-MsiexecSucceeded 'the repair' $exitCode 'a failure here is most likely InstallServices refusing to reconfigure a service it already registered'

	$service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
	Test-Check 'the service is still registered after the repair' ($null -ne $service)
	Test-Sentinel 'repair'
}

function Test-Uninstall
{
	Write-Step 'Step 8: uninstalling'

	$exitCode = Invoke-Msiexec 'uninstall' @('/x', $Msi)
	Test-MsiexecSucceeded 'the uninstall' $exitCode 'see the log path above'

	Test-Check "the install folder is gone: $InstallFolder" (-not (Test-Path -LiteralPath $InstallFolder))
	Test-Check 'the service is gone' ($null -eq (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue))

	$state = Get-FirewallRuleState $FirewallRuleName
	if ($state.Readable)
	{
		Test-Check 'the firewall rule is gone' (-not $state.Present)
	}

	Test-Check 'the event-log source is gone' (-not (Test-Path -LiteralPath $EventSourceKey))
	# NOTE: nothing here asserts what happens to the event *log* named Dataphor, which holds the entries the
	# source wrote. docs\users-guide\installing-dataphor.md tells an administrator the log and its contents
	# are left behind, which follows from Windows Installer removing only the keys it authored, but has never
	# been observed on a machine. If this script is ever run, read the log key after the uninstall and either
	# assert it here or correct that page.
	Test-Check "the Start-menu folder is gone: $StartMenuFolder" (-not (Test-Path -LiteralPath $StartMenuFolder))
	Test-Check "Add/Remove Programs holds no ${ProductVersionPrefix}x $ProductName entry" (@(Get-OurProductEntries).Count -eq 0)
	Test-OtherProductsUntouched 'uninstall'

	# And the half of the uninstall that matters most: everything under %ProgramData% stays, because an operator
	# uninstalls to replace the product and not to lose the database.
	Test-Check "the instance folder is still there: $InstanceFolder" (Test-Path -LiteralPath $InstanceFolder -PathType Container)
	Test-Check "the machine's instance list is still there: $InstanceConfigurationFile" (Test-Path -LiteralPath $InstanceConfigurationFile -PathType Leaf)
	Test-Sentinel 'uninstall'
}

# ---------------------------------------------------------------------------------------------------------------------
# The scenarios
# ---------------------------------------------------------------------------------------------------------------------

function Invoke-MainSequence
{
	if (Test-PreviousMsiGiven)
	{
		Write-Step 'Step 1: installing the previous package, so that step 3 is an upgrade of it'
		$exitCode = Invoke-Msiexec 'previous' @('/i', $PreviousMsi)
		Test-MsiexecSucceeded 'the previous package''s install' $exitCode 'see the log path above'
	}

	New-Sentinel

	Write-Step 'Step 3: installing the package under test'
	$exitCode = Invoke-Msiexec 'install' @('/i', $Msi)
	Test-MsiexecSucceeded 'the install' $exitCode 'see the log path above'

	Test-InstalledFiles
	Test-ServiceRegistration
	Test-FirewallRule $true
	Test-EventLogSource
	Test-StartMenu
	Test-ServiceRunsAndServes
	Test-Instance
	Test-Sentinel 'install'
	Test-OtherProductsUntouched 'install'
	Test-Upgrade
	Test-Repair
	Test-Uninstall
}

<#
	The firewall-disabled scenario. IgnoreFailure="yes" on the firewall exception keeps the install from failing on a
	machine whose Windows Firewall service is disabled or replaced by a third-party one; its cost is silence about a
	genuine failure, so the trade is only right if the install really does succeed without the rule.
#>
function Invoke-FirewallDisabledScenario
{
	Write-Step 'Firewall-disabled scenario: stopping the Windows Firewall service'

	$firewall = Get-Service -Name 'MpsSvc' -ErrorAction SilentlyContinue
	if ($null -eq $firewall)
	{
		Test-Check 'the Windows Firewall service (MpsSvc) is on this machine' $false 'this machine has no Windows Firewall service, so the scenario is already its own answer; install and check for the rule by hand'
	}
	else
	{
		Stop-Service -Name 'MpsSvc' -Force -ErrorAction SilentlyContinue
		Start-Sleep -Seconds 2
		$firewall.Refresh()
		Test-Check 'the Windows Firewall service is stopped' ($firewall.Status -ne 'Running') "its status is $($firewall.Status); a Windows that refuses to stop it needs the service's start type set to disabled and a reboot"
	}

	$exitCode = Invoke-Msiexec 'firewall-disabled-install' @('/i', $Msi)
	Test-MsiexecSucceeded 'the install with no firewall service' $exitCode 'IgnoreFailure="yes" on the firewall exception is what should have kept this from failing'
	Test-InstalledFiles
	Test-ServiceRegistration
	Test-FirewallRule $false

	Write-Step 'Firewall-disabled scenario: putting the machine back'
	$exitCode = Invoke-Msiexec 'firewall-disabled-uninstall' @('/x', $Msi)
	Test-MsiexecSucceeded 'the uninstall' $exitCode 'see the log path above'
	if ($null -ne $firewall)
	{
		Start-Service -Name 'MpsSvc' -ErrorAction SilentlyContinue
	}
}

# ---------------------------------------------------------------------------------------------------------------------

Write-Host "Dataphor installer test" -ForegroundColor Cyan
Write-Host "   package under test: $Msi"
if (Test-PreviousMsiGiven)
{
	Write-Host "   previous package:   $PreviousMsi"
}
Write-Host "   logs:               $LogDirectory"

Test-Preconditions

if ($Validate)
{
	Write-Host ''
	Write-Host 'Preconditions only (-Validate): nothing was installed and nothing on this machine was changed.'
	Exit-WithSummary
}

if ($script:FailureCount -gt 0)
{
	Write-Host ''
	Write-Host 'Preconditions failed; nothing was installed.' -ForegroundColor Red
	Exit-WithSummary
}

if ($FirewallDisabled)
{
	Invoke-FirewallDisabledScenario
}
else
{
	Invoke-MainSequence
}

Exit-WithSummary

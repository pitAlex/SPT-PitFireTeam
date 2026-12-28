param(
    [Parameter(Mandatory)][string]$ServerRuntimeRoot,
    [Parameter(Mandatory)][ValidatePattern('^5\.\d+\.\d+$')][string]$SptVersion,
    [string]$ClientGameAssembly,
    [string]$ClientSptRoot,
    [string]$RepositoryRoot = (Split-Path $PSScriptRoot -Parent),
    [string]$ServerDll,
    [string]$ClientDll
)
# Checks real binaries. Does not start the game/server or simulate raid behavior.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Find-AspNetRuntime.ps1')
$aspNetRuntime = Find-AspNetRuntime
if (!$ServerDll) { $ServerDll = Join-Path $RepositoryRoot 'server/bin/Debug/net10.0/pitFireTeam.Server.dll' }
if (!$ClientDll) { $ClientDll = Join-Path $RepositoryRoot 'client/bin/Debug/net10.0/pitFireTeam.dll' }
$ServerRuntimeRoot = (Resolve-Path -LiteralPath $ServerRuntimeRoot).Path
$ServerDll = (Resolve-Path -LiteralPath $ServerDll).Path
$actualVersion = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $ServerRuntimeRoot 'SPTarkov.Server.Core.dll')).Version.ToString(3)
if ($actualVersion -ne $SptVersion) { throw "Expected SPT $SptVersion runtime, found $actualVersion in $ServerRuntimeRoot" }
if ([bool]$ClientGameAssembly -ne [bool]$ClientSptRoot) { throw 'Supply both ClientGameAssembly and ClientSptRoot for client checks.' }
[Reflection.Assembly]::LoadFrom((Join-Path $RepositoryRoot 'client/libs/Mono.Cecil.dll')) | Out-Null

# Cecil cannot see member references passed as strings. Check direct typeof(EFT type)
# lookups, including Type.GetField/GetProperty with constant BindingFlags and
# AccessTools methods with no explicit signature. This verifies names and kinds,
# not Harmony overload selection or the contents of native method bodies.
function Test-GameMemberLookups($Module) {
    $failures = [Collections.Generic.List[string]]::new()
    $checked = 0
    foreach ($type in $Module.GetTypes()) {
        foreach ($method in $type.Methods) {
            if (!$method.HasBody) { continue }
            foreach ($call in $method.Body.Instructions) {
                if ($call.OpCode.Code -ne 'Call' -and $call.OpCode.Code -ne 'Callvirt') { continue }
                $target = $call.Operand
                if ($target.Name -notin 'Field', 'Property', 'GetField', 'GetProperty', 'Method', 'DeclaredMethod') { continue }
                $name = $call.Previous
                if ($target.DeclaringType.FullName -eq 'System.Type') {
                    if ($target.Parameters.Count -eq 2 -and $name.OpCode.Code -like 'Ldc_I4*') { $name = $name.Previous }
                } elseif ($target.DeclaringType.FullName -ne 'HarmonyLib.AccessTools') { continue }
                elseif ($target.Name -in 'Method', 'DeclaredMethod') {
                    while ($name.OpCode.Code -eq 'Ldnull') { $name = $name.Previous }
                    if ($name.OpCode.Code -ne 'Ldstr') { continue }
                }

                $handle = $name.Previous
                if ($handle.OpCode.Code -ne 'Call' -or $handle.Operand.Name -ne 'GetTypeFromHandle') { continue }
                $token = $handle.Previous
                if ($token.OpCode.Code -ne 'Ldtoken' -or $token.Operand.Scope.Name -ne 'Assembly-CSharp') { continue }
                $kind = $target.Name -replace '^Get', ''
                $owner = $token.Operand.GetElementType()
                $caller = "$($type.FullName)::$($method.Name)"
                if ($name.OpCode.Code -ne 'Ldstr') {
                    $failures.Add("$caller uses a dynamic $kind name on $owner. Use a typed member or literal name.")
                    continue
                }
                $checked++
                $definition = $owner.Resolve()
                while ($null -ne $definition) {
                    $members = switch ($kind) {
                        'Field'    { $definition.Fields }
                        'Property' { $definition.Properties }
                        default    { $definition.Methods }
                    }
                    if ($members.Name -ccontains $name.Operand) { break }
                    if (!$definition.BaseType -or $kind -eq 'DeclaredMethod') { $definition = $null; break }
                    $definition = $definition.BaseType.GetElementType().Resolve()
                }
                if ($null -eq $definition) {
                    $failures.Add("$caller expects $kind $owner.$($name.Operand)")
                }
            }
        }
    }
    if ($failures.Count) {
        throw "Invalid game reflection lookups ($($failures.Count)):`n$($failures -join [Environment]::NewLine)"
    }
    return $checked
}

function Test-ClientSptDependency($Module) {
    $attributes = @($Module.GetTypes().CustomAttributes | Where-Object {
        $_.AttributeType.FullName -eq 'BepInEx.BepInDependency' -and
        $_.ConstructorArguments[0].Value -eq 'com.sptushonka.core'
    })
    if ($attributes.Count -ne 1) { throw 'Expected one SPT Core dependency on the client.' }
    # Use the installed loader's parser. A bare version here means exact equality.
    $arguments = $attributes[0].ConstructorArguments
    $dependency = [BepInEx.BepInDependency]::new($arguments[0].Value, [string]$arguments[1].Value)
    foreach ($candidate in '4.1.6', '5.0.0', '5.0.1', '5.1.0', '5.99.9', '6.0.0', $SptVersion) {
        if ($dependency.VersionRange.IsSatisfied($candidate, $false, $false) -ne $candidate.StartsWith('5.')) {
            throw "Unexpected client SPT range result for $candidate with $($dependency.VersionRange)"
        }
    }
}

function Test-ClientPhysicsBuffers($Module) {
    # IL2CPP copies managed arrays into fresh native storage. Unity fills only that
    # copy. Reject implicit conversions of physics result buffers, including in helpers.
    $failures = [Collections.Generic.List[string]]::new()
    $queries = 0
    foreach ($type in $Module.GetTypes()) {
        foreach ($method in $type.Methods) {
            if (!$method.HasBody) { continue }
            foreach ($instruction in $method.Body.Instructions) {
                if ($instruction.OpCode.Code -ne 'Call') { continue }
                $target = $instruction.Operand
                if ($target.Name -like '*NonAlloc' -and $target.DeclaringType.FullName -in 'UnityEngine.Physics','UnityEngine.Physics2D') {
                    $queries++
                }
                if ($target.Name -ne 'op_Implicit' -or !$target.Parameters[0].ParameterType.IsArray) { continue }
                $owner = $target.DeclaringType
                if ($owner.Namespace -ne 'Il2CppInterop.Runtime.InteropTypes.Arrays' -or !$owner.IsGenericInstance) { continue }
                $element = $owner.GenericArguments[0].FullName
                if ($element -match '^UnityEngine\.(RaycastHit|Collider)(2D)?$') {
                    $failures.Add("$($type.FullName)::$($method.Name) copies $element[] into a temporary native array")
                }
            }
        }
    }
    if ($failures.Count) {
        throw "Use the same native buffer for the query and its results:`n$($failures -join [Environment]::NewLine)"
    }
    Write-Verbose "Checked $queries non-allocating physics calls for managed result buffers."
}

function Test-MemberReferences([string]$Dll, [string[]]$SearchRoots, [bool]$Client) {
    $resolver = [Mono.Cecil.DefaultAssemblyResolver]::new()
    # Avoid silently resolving game/SPT dependencies from the caller's working directory.
    foreach ($path in @($resolver.GetSearchDirectories())) { $resolver.RemoveSearchDirectory($path) }
    foreach ($path in $SearchRoots) { $resolver.AddSearchDirectory($path) }
    $parameters = [Mono.Cecil.ReaderParameters]::new()
    $parameters.AssemblyResolver = $resolver
    $module = [Mono.Cecil.ModuleDefinition]::ReadModule($Dll, $parameters)
    try {
        $dependencies = @($module.AssemblyReferences | Where-Object {
            if ($Client) { $_.Name -like 'SPTushonka.*' } else { $_.Name -like 'SPTarkov.*' }
        })
        if ($dependencies.Count -eq 0) { throw "No SPT dependencies found in $Dll" }
        foreach ($dependency in $dependencies) {
            if ($dependency.Version.Major -ne 5) {
                throw "Expected an SPT 5.x reference: $dependency in $Dll"
            }
            $runtimeDependency = $resolver.Resolve($dependency)
            if ($runtimeDependency.Name.Version.Major -ne 5 -or $runtimeDependency.Name.Version -lt $dependency.Version) {
                throw "Runtime $($runtimeDependency.Name) cannot satisfy $dependency"
            }
        }
        $checkedTypes = 0
        $checkedMembers = 0
        foreach ($reference in @($module.GetTypeReferences()) + @($module.GetMemberReferences())) {
            $type = if ($reference -is [Mono.Cecil.TypeReference]) { $reference } else { $reference.DeclaringType }
            $scope = $type.GetElementType().Scope.Name
            $relevant = if ($Client) { $scope -eq 'Assembly-CSharp' -or $scope -like 'SPTushonka.*' } else { $scope -like 'SPTarkov.*' }
            if (!$relevant) { continue }
            $resolved = $reference.Resolve()
            if ($null -eq $resolved) { throw "Missing runtime API: $reference" }
            if ($reference -is [Mono.Cecil.TypeReference]) { $checkedTypes++ } else { $checkedMembers++ }
        }
        if ($Client) {
            Test-ClientSptDependency $module
            Test-ClientPhysicsBuffers $module
        }
        $lookups = if ($Client) { Test-GameMemberLookups $module } else { 0 }
        [pscustomobject]@{ Binary = [IO.Path]::GetFileName($Dll); Types = $checkedTypes; Members = $checkedMembers; GameLookups = $lookups }
    }
    finally { $module.Dispose(); $resolver.Dispose() }
}

if (-not ('PitFireTeam.SptCompatibilityTests.Loader' -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
namespace PitFireTeam.SptCompatibilityTests {
    public sealed class Loader : AssemblyLoadContext {
        private readonly string root;
        private readonly string aspNet;
        private readonly string modDirectory;
        private Loader(string root, string aspNet, string modDirectory) : base("pitFireTeam-compatibility", true) {
            this.root = root;
            this.aspNet = aspNet;
            this.modDirectory = modDirectory;
        }
        protected override Assembly Load(AssemblyName name) {
            string path = Path.Combine(root, name.Name + ".dll");
            if (!File.Exists(path)) path = Path.Combine(aspNet, name.Name + ".dll");
            if (!File.Exists(path)) path = Path.Combine(modDirectory, name.Name + ".dll");
            if (!File.Exists(path)) return null;
            // Do not let a custom resolver override the normal minimum-version rule.
            if (AssemblyName.GetAssemblyName(path).Version < name.Version) return null;
            return LoadFromAssemblyPath(path);
        }
        public static string Smoke(string root, string modPath, string aspNet) {
            var context = new Loader(root, aspNet, Path.GetDirectoryName(modPath));
            try {
                var core = context.LoadFromAssemblyPath(Path.Combine(root, "SPTarkov.Server.Core.dll"));
                var contract = core.GetType("SPTarkov.Server.Core.Models.Spt.Mod.IModMetadata", true);
                var mod = context.LoadFromAssemblyPath(modPath);
                // Match the server's type enumeration and IModMetadata activation boundary.
                var types = mod.GetTypes();
                var metadataType = types.Single(t => contract.IsAssignableFrom(t));
                var metadata = Activator.CreateInstance(metadataType);
                var range = metadataType.GetProperty("SptVersion").GetValue(metadata);
                var satisfies = range.GetType().GetMethod("IsSatisfied", new[] { typeof(string), typeof(bool), typeof(bool) });
                foreach (string candidate in new[] { "4.1.0", "4.1.6", "5.0.0", "5.0.1", "5.0.9", "5.1.0", "5.99.9", "6.0.0", core.GetName().Version.ToString(3) }) {
                    bool accepted = (bool)satisfies.Invoke(range, new object[] { candidate, false, false });
                    if (accepted != candidate.StartsWith("5.")) throw new Exception("Unexpected SPT range result: " + candidate);
                }
                return "SPT " + core.GetName().Version + ": " + types.Length + " mod types loaded; metadata accepts 5.x and rejects 4.1 and 6.0.";
            }
            catch (ReflectionTypeLoadException e) {
                throw new Exception(string.Join(Environment.NewLine, e.LoaderExceptions.Select(x => x.Message)), e);
            }
            finally { context.Unload(); }
        }
    }
}
"@
}

Test-MemberReferences $ServerDll @($ServerRuntimeRoot, $aspNetRuntime, [IO.Path]::GetDirectoryName([object].Assembly.Location)) $false
[PitFireTeam.SptCompatibilityTests.Loader]::Smoke($ServerRuntimeRoot, $ServerDll, $aspNetRuntime)
if ($ClientGameAssembly) {
    $ClientGameAssembly = (Resolve-Path -LiteralPath $ClientGameAssembly).Path
    if ([IO.Path]::GetFileName($ClientGameAssembly) -ne 'Assembly-CSharp.dll') { throw 'ClientGameAssembly must be named Assembly-CSharp.dll.' }
    $ClientSptRoot = (Resolve-Path -LiteralPath $ClientSptRoot).Path
    $ClientDll = (Resolve-Path -LiteralPath $ClientDll).Path
    $bepInEx = Split-Path -Parent ([IO.Path]::GetDirectoryName($ClientGameAssembly))
    [Reflection.Assembly]::LoadFrom((Join-Path $bepInEx 'core/SemanticVersioning.dll')) | Out-Null
    [Reflection.Assembly]::LoadFrom((Join-Path $bepInEx 'core/BepInEx.Core.dll')) | Out-Null
    Test-MemberReferences $ClientDll @(
        [IO.Path]::GetDirectoryName($ClientGameAssembly),
        $ClientSptRoot,
        (Join-Path $bepInEx 'core'),
        (Join-Path $bepInEx 'plugins'),
        (Join-Path $ClientSptRoot 'ConfigurationManager'),
        [IO.Path]::GetDirectoryName([object].Assembly.Location)
    ) $true
}

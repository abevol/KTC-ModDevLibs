using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Serialized;
using AsmResolver.DotNet.Signatures;

namespace VerifyCoreAbi;

internal static class Program
{
    private static readonly string[] RequiredCoreAssemblies =
    [
        "BepInEx.Core.dll",
        "BepInEx.Preloader.Core.dll",
        "BepInEx.Unity.Common.dll",
        "BepInEx.Unity.IL2CPP.dll",
        "Cpp2IL.Core.dll",
        "LibCpp2IL.dll",
        "AsmResolver.DotNet.dll",
        "AssetRipper.Primitives.dll",
        "Il2CppInterop.Common.dll",
        "Il2CppInterop.Generator.dll",
        "Il2CppInterop.Runtime.dll",
        "Il2CppInterop.HarmonySupport.dll",
        "TerraFX.Interop.Windows.dll",
    ];

    private sealed record LoadedAssembly(string FileName, AssemblyDefinition Definition);

    private sealed class CoreAssemblyResolver : IAssemblyResolver
    {
        private readonly Dictionary<string, LoadedAssembly> _localAssemblies;
        private readonly string? _runtimeSharedDir;
        private readonly ModuleReaderParameters _readerParameters;
        private readonly Dictionary<string, AssemblyDefinition?> _sharedCache =
            new(StringComparer.OrdinalIgnoreCase);

        public CoreAssemblyResolver(
            Dictionary<string, LoadedAssembly> localAssemblies,
            string? runtimeSharedDir,
            ModuleReaderParameters readerParameters)
        {
            _localAssemblies = localAssemblies;
            _runtimeSharedDir = runtimeSharedDir;
            _readerParameters = readerParameters;
        }

        public ResolutionStatus Resolve(
            AssemblyDescriptor assembly,
            ModuleDefinition? originModule,
            out AssemblyDefinition? result)
        {
            var simpleName = assembly.Name;
            if (string.IsNullOrEmpty(simpleName))
            {
                result = null;
                return ResolutionStatus.InvalidReference;
            }

            if (_localAssemblies.TryGetValue(simpleName, out var local))
            {
                result = local.Definition;
                return ResolutionStatus.Success;
            }

            if (_sharedCache.TryGetValue(simpleName, out var cached))
            {
                result = cached;
                return cached != null ? ResolutionStatus.Success : ResolutionStatus.AssemblyNotFound;
            }

            AssemblyDefinition? loaded = null;
            if (!string.IsNullOrEmpty(_runtimeSharedDir))
            {
                var candidate = Path.Combine(_runtimeSharedDir, simpleName + ".dll");
                if (File.Exists(candidate))
                {
                    try
                    {
                        loaded = AssemblyDefinition.FromFile(candidate, _readerParameters, false);
                    }
                    catch (BadImageFormatException)
                    {
                        loaded = null;
                    }
                }
            }

            _sharedCache[simpleName] = loaded;
            result = loaded;
            return loaded != null ? ResolutionStatus.Success : ResolutionStatus.AssemblyNotFound;
        }
    }

    private static int Main(string[] args)
    {
        if (args.Length != 1 || string.IsNullOrWhiteSpace(args[0]))
        {
            Console.Error.WriteLine("Usage: VerifyCoreAbi <core-dir>");
            return 2;
        }

        var coreDir = Path.GetFullPath(args[0]);
        if (!Directory.Exists(coreDir))
        {
            Console.Error.WriteLine($"Error: Directory does not exist: {coreDir}");
            return 2;
        }

        var errors = new List<string>();

        // 1. Forbidden leftover files check
        foreach (var filePath in Directory.EnumerateFiles(coreDir, "*", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(filePath);
            if (name.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase) ||
                (name.StartsWith("System.", StringComparison.OrdinalIgnoreCase) &&
                 name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) ||
                name.Equals("Il2CppInterop.StructGenerator.dll", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"[ForbiddenFile] {name}");
            }
        }

        // 2. Required core assemblies check
        foreach (var required in RequiredCoreAssemblies)
        {
            if (!File.Exists(Path.Combine(coreDir, required)))
                errors.Add($"[MissingAssembly] {required}");
        }

        // 3. Load all managed DLLs and configure local + .NET shared runtime resolver
        var readerParams = new ModuleReaderParameters();
        var localAssemblies = new Dictionary<string, LoadedAssembly>(StringComparer.OrdinalIgnoreCase);
        var skippedNative = 0;

        foreach (var dllPath in Directory.EnumerateFiles(coreDir, "*.dll", SearchOption.TopDirectoryOnly)
                     .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var fileName = Path.GetFileName(dllPath);
            try
            {
                var asm = AssemblyDefinition.FromFile(dllPath, readerParams, false);
                var simpleName = asm.Name?.Value;
                if (string.IsNullOrEmpty(simpleName))
                {
                    errors.Add($"[InvalidAssembly] {fileName} has empty assembly name");
                    continue;
                }

                if (!localAssemblies.TryAdd(simpleName, new LoadedAssembly(fileName, asm)))
                {
                    var existing = localAssemblies[simpleName];
                    errors.Add($"[DuplicateAssembly] {fileName} duplicates {existing.FileName} ({simpleName})");
                }
            }
            catch (BadImageFormatException)
            {
                skippedNative++;
            }
            catch (Exception ex)
            {
                errors.Add($"[LoadError] {fileName}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        var runtimeSharedDir = Path.GetDirectoryName(typeof(object).Assembly.Location);
        var resolver = new CoreAssemblyResolver(localAssemblies, runtimeSharedDir, readerParams);
        var runtimeContext = new RuntimeContext(
            DotNetRuntimeInfo.NetCoreApp(Environment.Version.Major, Environment.Version.Minor),
            resolver,
            null,
            readerParams);
        var comparer = new SignatureComparer(runtimeContext);

        var checkedAsmRefs = 0;
        var checkedTypeRefs = 0;
        var checkedMemberRefs = 0;

        foreach (var loaded in localAssemblies.Values.OrderBy(a => a.FileName, StringComparer.OrdinalIgnoreCase))
        {
            var module = loaded.Definition.ManifestModule;
            if (module == null)
                continue;

            // 4. AssemblyReference version compatibility check
            foreach (var asmRef in module.AssemblyReferences)
            {
                var refName = asmRef.Name?.Value;
                if (string.IsNullOrEmpty(refName))
                    continue;

                if (!localAssemblies.TryGetValue(refName, out var actual))
                    continue;

                checkedAsmRefs++;
                var expectedVer = asmRef.Version;
                var actualVer = actual.Definition.Version;
                if (expectedVer != null && actualVer != null)
                {
                    // Skip unversioned AssemblyRefs (0.0.0.0, e.g. IL-authored MonoMod.ILHelpers -> MonoMod.Backports).
                    var isUnversionedRef =
                        expectedVer.Major == 0 &&
                        expectedVer.Minor == 0 &&
                        expectedVer.Build <= 0 &&
                        expectedVer.Revision <= 0;
                    if (!isUnversionedRef && (actualVer.Major != expectedVer.Major || actualVer < expectedVer))
                    {
                        errors.Add(
                            $"[VersionMismatch] {loaded.FileName} -> {actual.FileName}: " +
                            $"references {refName} {expectedVer}, actual is {actualVer}");
                    }
                }
            }

            // 5a. Cross-assembly TypeReference resolution check
            foreach (var typeRef in module.GetImportedTypeReferences())
            {
                var targetAsmName = GetScopeAssemblyName(typeRef.Scope);
                if (string.IsNullOrEmpty(targetAsmName) || !localAssemblies.ContainsKey(targetAsmName))
                    continue;

                checkedTypeRefs++;
                var status = typeRef.Resolve(runtimeContext, out var resolvedType);
                if (status != ResolutionStatus.Success || resolvedType == null)
                {
                    errors.Add(
                        $"[TypeMissing] {loaded.FileName} -> {targetAsmName}: " +
                        $"{typeRef.FullName} (status={status})");
                }
            }

            // 5b. Cross-assembly MemberReference resolution check
            foreach (var memberRef in module.GetImportedMemberReferences())
            {
                var targetType = ResolveParentType(memberRef.Parent, runtimeContext);
                if (targetType == null)
                    continue;

                var targetAsmName = targetType.DeclaringModule?.Assembly?.Name?.Value;
                if (string.IsNullOrEmpty(targetAsmName) ||
                    !localAssemblies.TryGetValue(targetAsmName, out var targetAsm))
                {
                    continue;
                }

                checkedMemberRefs++;

                if (memberRef.TryResolve(runtimeContext, out _))
                    continue;

                if (ResolveMemberInHierarchy(memberRef, targetType, runtimeContext, comparer))
                    continue;

                var overloads = CollectSameNameMembers(memberRef, targetType, runtimeContext);
                var overloadText = overloads.Count > 0 ? string.Join("; ", overloads) : "<none>";
                errors.Add(
                    $"[MemberMissing] {loaded.FileName} -> {targetAsm.FileName}: " +
                    $"{targetType.FullName}::{memberRef.Name} | ref={FormatMemberSignature(memberRef)} | " +
                    $"available=[{overloadText}]");
            }
        }

        Console.WriteLine(
            $"VerifyCoreAbi: dir={coreDir} | managed={localAssemblies.Count} | nativeSkipped={skippedNative} | " +
            $"asmRefs={checkedAsmRefs} | typeRefs={checkedTypeRefs} | memberRefs={checkedMemberRefs} | errors={errors.Count}");

        if (errors.Count > 0)
        {
            foreach (var err in errors)
                Console.Error.WriteLine(err);
            return 1;
        }

        Console.WriteLine("VerifyCoreAbi: OK");
        return 0;
    }

    private static string? GetScopeAssemblyName(IResolutionScope? scope)
    {
        var visited = new HashSet<IResolutionScope>();
        var current = scope;
        while (current != null && visited.Add(current))
        {
            switch (current)
            {
                case AssemblyReference asmRef:
                    return asmRef.Name?.Value;
                case TypeReference parentType:
                    current = parentType.Scope;
                    break;
                default:
                    return null;
            }
        }

        return null;
    }

    private static TypeDefinition? ResolveParentType(IMemberRefParent? parent, RuntimeContext runtimeContext)
    {
        return parent switch
        {
            TypeDefinition typeDef => typeDef,
            TypeReference typeRef => typeRef.Resolve(runtimeContext, out var resolved) == ResolutionStatus.Success
                ? resolved
                : null,
            TypeSpecification typeSpec => ResolveTypeDefOrRef(
                typeSpec.Signature?.GetUnderlyingTypeDefOrRef(),
                runtimeContext),
            _ => null,
        };
    }

    private static TypeDefinition? ResolveTypeDefOrRef(ITypeDefOrRef? typeDefOrRef, RuntimeContext runtimeContext)
    {
        return typeDefOrRef switch
        {
            TypeDefinition td => td,
            TypeReference tr => tr.Resolve(runtimeContext, out var resolved) == ResolutionStatus.Success
                ? resolved
                : null,
            TypeSpecification ts => ResolveTypeDefOrRef(
                ts.Signature?.GetUnderlyingTypeDefOrRef(),
                runtimeContext),
            _ => null,
        };
    }

    private static bool ResolveMemberInHierarchy(
        MemberReference memberRef,
        TypeDefinition startType,
        RuntimeContext runtimeContext,
        SignatureComparer comparer)
    {
        var memberName = memberRef.Name?.Value;
        if (string.IsNullOrEmpty(memberName))
            return false;

        var methodSig = memberRef.Signature as MethodSignature;
        var fieldSig = memberRef.Signature as FieldSignature;
        if (methodSig == null && fieldSig == null)
            return false;

        var visited = new HashSet<TypeDefinition>();
        var queue = new Queue<TypeDefinition>();
        queue.Enqueue(startType);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!visited.Add(current))
                continue;

            if (methodSig != null)
            {
                foreach (var method in current.Methods)
                {
                    if (string.Equals(method.Name?.Value, memberName, StringComparison.Ordinal) &&
                        method.Signature != null &&
                        comparer.Equals(method.Signature, methodSig))
                    {
                        return true;
                    }
                }
            }
            else if (fieldSig != null)
            {
                foreach (var field in current.Fields)
                {
                    if (string.Equals(field.Name?.Value, memberName, StringComparison.Ordinal) &&
                        field.Signature != null &&
                        comparer.Equals(field.Signature, fieldSig))
                    {
                        return true;
                    }
                }
            }

            if (current.BaseType != null)
            {
                var baseDef = ResolveTypeDefOrRef(current.BaseType, runtimeContext);
                if (baseDef != null && !visited.Contains(baseDef))
                    queue.Enqueue(baseDef);
            }

            foreach (var iface in current.Interfaces)
            {
                var ifaceDef = ResolveTypeDefOrRef(iface.Interface, runtimeContext);
                if (ifaceDef != null && !visited.Contains(ifaceDef))
                    queue.Enqueue(ifaceDef);
            }
        }

        return false;
    }

    private static List<string> CollectSameNameMembers(
        MemberReference memberRef,
        TypeDefinition startType,
        RuntimeContext runtimeContext)
    {
        var results = new List<string>();
        var memberName = memberRef.Name?.Value;
        if (string.IsNullOrEmpty(memberName))
            return results;

        var isMethod = memberRef.Signature is MethodSignature;
        var isField = memberRef.Signature is FieldSignature;
        var visited = new HashSet<TypeDefinition>();
        var queue = new Queue<TypeDefinition>();
        queue.Enqueue(startType);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!visited.Add(current))
                continue;

            if (isMethod)
            {
                foreach (var method in current.Methods)
                {
                    if (string.Equals(method.Name?.Value, memberName, StringComparison.Ordinal))
                        results.Add(FormatMethodDefinition(current, method));
                }
            }
            else if (isField)
            {
                foreach (var field in current.Fields)
                {
                    if (string.Equals(field.Name?.Value, memberName, StringComparison.Ordinal))
                        results.Add($"{field.Signature?.FieldType} {current.Name}::{field.Name}");
                }
            }

            if (current.BaseType != null)
            {
                var baseDef = ResolveTypeDefOrRef(current.BaseType, runtimeContext);
                if (baseDef != null && !visited.Contains(baseDef))
                    queue.Enqueue(baseDef);
            }

            foreach (var iface in current.Interfaces)
            {
                var ifaceDef = ResolveTypeDefOrRef(iface.Interface, runtimeContext);
                if (ifaceDef != null && !visited.Contains(ifaceDef))
                    queue.Enqueue(ifaceDef);
            }
        }

        return results;
    }

    private static string FormatMemberSignature(MemberReference memberRef)
    {
        return memberRef.Signature switch
        {
            MethodSignature m =>
                $"{m.ReturnType} {memberRef.Name}({string.Join(", ", m.ParameterTypes)})",
            FieldSignature f =>
                $"{f.FieldType} {memberRef.Name}",
            _ => memberRef.Signature?.ToString() ?? "<null>",
        };
    }

    private static string FormatMethodDefinition(TypeDefinition owner, MethodDefinition method)
    {
        var sig = method.Signature;
        if (sig == null)
            return $"{owner.Name}::{method.Name}";

        return $"{sig.ReturnType} {owner.Name}::{method.Name}({string.Join(", ", sig.ParameterTypes)})";
    }
}

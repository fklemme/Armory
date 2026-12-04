using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

// Checks that every game and Unity type and member Armory.dll uses still exists in an
// installed RimWorld (1.7 or later: Assembly-CSharp.dll and UnityStubs.dll in the game
// folder). Matching is by type full name, member name and parameter count; inherited
// members are searched through base types. Generic instantiations are skipped.
//
//   dotnet run --project tools/ApiCheck -c Release [-- <Armory.dll> <gameDir>]
//
// Exit code 0 when nothing is missing.
var repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
var mod = args.Length > 0 ? args[0] : Path.Combine(repo, "Assemblies", "Armory.dll");
var gameDir = args.Length > 1 ? args[1] : @"C:\Program Files (x86)\Steam\steamapps\common\RimWorld";
Console.WriteLine($"mod:  {mod}");
Console.WriteLine($"game: {gameDir}");
var targets = new Dictionary<string, (MetadataReader r, PEReader pe)>();
foreach (var f in new[] { "Assembly-CSharp.dll", "UnityStubs.dll" })
{
    var pe = new PEReader(File.OpenRead(Path.Combine(gameDir, f)));
    targets[f] = (pe.GetMetadataReader(), pe);
}
// type full name -> (reader, handle)
var types = new Dictionary<string, (MetadataReader r, TypeDefinitionHandle h)>();
foreach (var (r, _) in targets.Values)
    foreach (var h in r.TypeDefinitions)
        types[FullName(r, h)] = (r, h);
// type forwarders in UnityStubs/Assembly-CSharp
var forwarded = new HashSet<string>();
foreach (var (r, _) in targets.Values)
    foreach (var h in r.ExportedTypes)
    {
        var e = r.GetExportedType(h);
        forwarded.Add((e.Namespace.IsNil ? "" : r.GetString(e.Namespace) + ".") + r.GetString(e.Name));
    }

var modPe = new PEReader(File.OpenRead(mod)); var m = modPe.GetMetadataReader();
bool Relevant(TypeReferenceHandle h, out string full)
{
    full = TypeRefName(m, h);
    var tr = m.GetTypeReference(h);
    var scope = tr.ResolutionScope;
    while (scope.Kind == HandleKind.TypeReference) { tr = m.GetTypeReference((TypeReferenceHandle)scope); scope = tr.ResolutionScope; }
    if (scope.Kind != HandleKind.AssemblyReference) return false;
    var asm = m.GetString(m.GetAssemblyReference((AssemblyReferenceHandle)scope).Name);
    return asm == "Assembly-CSharp" || asm.StartsWith("UnityEngine");
}
int missing = 0, checkedTypes = 0, checkedMembers = 0;
foreach (var h in m.TypeReferences)
{
    if (!Relevant(h, out var full)) continue;
    checkedTypes++;
    if (!types.ContainsKey(full) && !forwarded.Contains(full)) { Console.WriteLine("MISSING TYPE " + full); missing++; }
}
foreach (var h in m.MemberReferences)
{
    var mr = m.GetMemberReference(h);
    if (mr.Parent.Kind != HandleKind.TypeReference) continue; // generic instantiations etc. skipped
    if (!Relevant((TypeReferenceHandle)mr.Parent, out var full)) continue;
    var name = m.GetString(mr.Name);
    int? pc = mr.GetKind() == MemberReferenceKind.Method ? ParamCount(m.GetBlobReader(mr.Signature)) : null;
    checkedMembers++;
    if (!types.ContainsKey(full)) continue; // reported or forwarded
    if (!FindMember(full, name, pc)) { Console.WriteLine($"MISSING MEMBER {full}::{name}" + (pc is int p ? $" ({p} params)" : " (field)")); missing++; }
}
Console.WriteLine($"checked {checkedTypes} types, {checkedMembers} members; missing {missing}");
return missing == 0 ? 0 : 1;

bool FindMember(string full, string name, int? pc)
{
    for (var cur = full; cur != null && types.TryGetValue(cur, out var t);)
    {
        var td = t.r.GetTypeDefinition(t.h);
        if (pc is int n)
        {
            foreach (var mh in td.GetMethods())
            {
                var md = t.r.GetMethodDefinition(mh);
                if (t.r.GetString(md.Name) == name && ParamCount(t.r.GetBlobReader(md.Signature)) == n) return true;
            }
        }
        else
        {
            foreach (var fh in td.GetFields()) if (t.r.GetString(t.r.GetFieldDefinition(fh).Name) == name) return true;
        }
        cur = BaseName(t.r, td.BaseType);
    }
    return false;
}
static int ParamCount(BlobReader b)
{
    var header = b.ReadSignatureHeader();
    if (header.IsGeneric) b.ReadCompressedInteger();
    return b.ReadCompressedInteger();
}
static string FullName(MetadataReader r, TypeDefinitionHandle h)
{
    var t = r.GetTypeDefinition(h);
    var n = r.GetString(t.Name);
    var decl = t.GetDeclaringType();
    if (!decl.IsNil) return FullName(r, decl) + "/" + n;
    var ns = r.GetString(t.Namespace);
    return ns.Length == 0 ? n : ns + "." + n;
}
static string TypeRefName(MetadataReader r, TypeReferenceHandle h)
{
    var t = r.GetTypeReference(h);
    var n = r.GetString(t.Name);
    if (t.ResolutionScope.Kind == HandleKind.TypeReference) return TypeRefName(r, (TypeReferenceHandle)t.ResolutionScope) + "/" + n;
    var ns = r.GetString(t.Namespace);
    return ns.Length == 0 ? n : ns + "." + n;
}
static string BaseName(MetadataReader r, EntityHandle h) => h.IsNil ? null : h.Kind switch
{
    HandleKind.TypeDefinition => FullName(r, (TypeDefinitionHandle)h),
    HandleKind.TypeReference => TypeRefName(r, (TypeReferenceHandle)h),
    _ => null // generic base: stop
};

// Copy of a game assembly in which everything is public, to compile against only.
using Mono.Cecil;
var r=new DefaultAssemblyResolver();r.AddSearchDirectory(Path.GetDirectoryName(args[0]));
var m=ModuleDefinition.ReadModule(args[0],new ReaderParameters{AssemblyResolver=r});
foreach(var t in m.GetTypes()){
 if(t.IsNested)t.IsNestedPublic=true;else t.IsPublic=true;
 var ev=t.Events.Select(e=>e.Name).ToHashSet();
 foreach(var f in t.Fields)if(!ev.Contains(f.Name))f.IsPublic=true;
 foreach(var x in t.Methods){x.IsPublic=true;if(x.HasBody)x.Body=new Mono.Cecil.Cil.MethodBody(x);}
}
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
m.Write(args[1]);Console.WriteLine(m.Types.Count+" types");

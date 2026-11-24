using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace Hullwalker
{
    /// <summary>
    /// Deck lock for Empyrion. On the main camera's pre-render, after the vessel and
    /// the player motor have both stepped, moves the local avatar by the ship's motion
    /// so the feet stay in ship space, and lets go when you leave the deck.
    /// </summary>
    [BepInPlugin(PluginGuid, "Hullwalker", "1.5.7")] // 1.5.7-proto (experiment; BepInEx needs a plain version number)
    [DefaultExecutionOrder(32000)]
    public class HullwalkerPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "dev.hullwalker";

        static ConfigEntry<bool> Enabled;
        static ConfigEntry<bool> ShowLabel;
        static ConfigEntry<KeyboardShortcut> ToggleKey;
        static ConfigEntry<float> StickDistance;
        static ConfigEntry<int> MissFrames;
        static ConfigEntry<float> LeaveHeight;
        static ConfigEntry<float> JumpGraceSeconds;
        static ConfigEntry<float> TeleportDistance;
        static ConfigEntry<int> RegroundFrames;
        static ConfigEntry<bool> EdgeGuard;
        static ConfigEntry<bool> ShipGravity;
        static ConfigEntry<float> SuitFallbackRadius;
        static HullwalkerPlugin Instance;

        static readonly HashSet<string> Noted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> Resolving = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static Dictionary<string, string> ModDlls;
        static BepInEx.Logging.ManualLogSource EarlyLog;
        static bool RoslynPatched;
        static bool ScriptResolvePatched;
        static bool InRoslynGuard;

        static Transform player;
        static Transform ship;
        static Quaternion prevShipRot = Quaternion.identity;
        static Vector3 prevShipPos = Vector3.zero;
        static Vector3 deckNormalLocal = Vector3.up;
        static float bootHeight = 1.65f;
        static Vector3 lastSet = Vector3.zero;
        static bool attached;
        static bool haveLast;
        static int misses;
        static string status = "HULLWALKER idle";
        static string loggedStatus;
        static Vector3 lastView;
        static bool haveView;
        static bool loggedMiss;
        static Text hudText;
        static readonly RaycastHit[] hits = new RaycastHit[16];

        // Doorstop only searches the game and BepInEx directories. Empyrion's main-menu
        // mod scan then GetTypes()s EmpyrionScripting and EPDMod before those mods have
        // registered their own folders, and Mono reports the sibling DLLs as missing.
        static HullwalkerPlugin()
        {
            AppDomain.CurrentDomain.AssemblyResolve += ResolveModSibling;
        }

        static BepInEx.Logging.ManualLogSource LogEarly()
        {
            if (EarlyLog == null) EarlyLog = BepInEx.Logging.Logger.CreateLogSource("Hullwalker");
            return EarlyLog;
        }

        static bool SkipResolve(string name)
        {
            if (string.IsNullOrEmpty(name)) return true;
            if (name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase)) return true;
            if (name.EndsWith(".XmlSerializers", StringComparison.OrdinalIgnoreCase)) return true;
            if (name.StartsWith("System", StringComparison.Ordinal)) return true;
            if (name.StartsWith("UnityEngine", StringComparison.Ordinal)) return true;
            if (name.StartsWith("Unity.", StringComparison.Ordinal)) return true;
            if (name.StartsWith("BepInEx", StringComparison.Ordinal)) return true;
            if (name.StartsWith("Harmony", StringComparison.Ordinal)) return true;
            if (name.StartsWith("Mono.", StringComparison.Ordinal)) return true;
            if (name == "mscorlib" || name == "netstandard" || name == "doorstop") return true;
            return false;
        }

        static Assembly ResolveModSibling(object sender, ResolveEventArgs args)
        {
            string name;
            try { name = new AssemblyName(args.Name).Name; }
            catch { return null; }
            if (SkipResolve(name)) return null;
            if (!Resolving.Add(name)) return null;
            try
            {
                var loaded = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < loaded.Length; i++)
                {
                    Assembly asm = loaded[i];
                    if (asm.IsDynamic || string.IsNullOrEmpty(asm.Location)) continue;
                    if (string.Equals(asm.GetName().Name, name, StringComparison.OrdinalIgnoreCase))
                        return asm;
                }

                string beside = BesideRequester(args.RequestingAssembly, name);
                if (beside != null) return LoadNoted(beside);

                string probed = ProbeDll(name);
                if (probed != null) return LoadNoted(probed);

                EnsureIndex();
                string indexed;
                if (ModDlls != null && ModDlls.TryGetValue(name, out indexed))
                    return LoadNoted(indexed);
                return null;
            }
            catch (Exception ex)
            {
                try { LogEarly().LogWarning("Resolve " + name + " failed: " + ex.Message); }
                catch { }
                return null;
            }
            finally
            {
                Resolving.Remove(name);
            }
        }

        static string BesideRequester(Assembly requesting, string name)
        {
            if (requesting == null || requesting.IsDynamic || string.IsNullOrEmpty(requesting.Location))
                return null;
            string dir = Path.GetDirectoryName(requesting.Location);
            if (string.IsNullOrEmpty(dir)) return null;
            string path = Path.Combine(dir, name + ".dll");
            return File.Exists(path) ? path : null;
        }

        static Assembly LoadNoted(string path)
        {
            Assembly asm = Assembly.LoadFrom(path);
            try { LogEarly().LogInfo("Resolved " + Path.GetFileName(path)); }
            catch { }
            return asm;
        }

        static void EnsureIndex()
        {
            if (ModDlls != null) return;
            ModDlls = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string root = InstallRoot();
            if (string.IsNullOrEmpty(root)) return;
            try { LogEarly().LogInfo("Mod folders: " + Path.Combine(root, "Content", "Mods")); }
            catch { }
            IndexTree(Path.Combine(root, "Content", "Mods"), 3);
            if (ModDlls.Count == 0) IndexTree(Path.Combine(root, "Content", "mods"), 3);
            string saves = Path.Combine(root, "Saves", "Games");
            if (!Directory.Exists(saves)) return;
            string[] games = Directory.GetDirectories(saves);
            for (int i = 0; i < games.Length; i++)
                IndexTree(Path.Combine(games[i], "Mods"), 3);
        }

        static void IndexTree(string dir, int depth)
        {
            if (depth < 0 || !Directory.Exists(dir)) return;
            string[] files;
            try { files = Directory.GetFiles(dir, "*.dll"); }
            catch { return; }
            for (int i = 0; i < files.Length; i++)
            {
                string key = Path.GetFileNameWithoutExtension(files[i]);
                if (SkipResolve(key)) continue;
                if (!ModDlls.ContainsKey(key)) ModDlls.Add(key, files[i]);
            }
            if (depth == 0) return;
            string[] subs;
            try { subs = Directory.GetDirectories(dir); }
            catch { return; }
            for (int i = 0; i < subs.Length; i++)
                IndexTree(subs[i], depth - 1);
        }

        // v1.20 runs from Client\Empyrion.exe. Content\Mods is one level up.
        static string InstallRoot()
        {
            string root = Paths.GameRootPath;
            if (string.IsNullOrEmpty(root)) return root;
            if (Directory.Exists(Path.Combine(root, "Content", "Mods"))) return root;
            string parent = Path.GetDirectoryName(root);
            if (!string.IsNullOrEmpty(parent) && Directory.Exists(Path.Combine(parent, "Content", "Mods")))
                return parent;
            return root;
        }

        static bool LoadedWithLocation(string name)
        {
            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < loaded.Length; i++)
            {
                if (loaded[i].IsDynamic) continue;
                if (!string.Equals(loaded[i].GetName().Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(loaded[i].Location)) return true;
            }
            return false;
        }

        // LoadFrom has to happen here, not inside AssemblyResolve. Mono leaves Location
        // empty on assemblies loaded from that callback, and Empyrion's Roslyn script
        // domain then refuses them and retries a null init every frame.
        static void PreloadModDlls()
        {
            EnsureIndex();
            if (ModDlls == null) return;
            foreach (KeyValuePair<string, string> kv in ModDlls)
            {
                if (kv.Value.IndexOf("EmpyrionScripting", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (kv.Key.IndexOf("Interop", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (LoadedWithLocation(kv.Key)) continue;
                try
                {
                    Assembly asm = Assembly.LoadFrom(kv.Value);
                    if (string.IsNullOrEmpty(asm.Location))
                        LogEarly().LogWarning("Preloaded " + kv.Key + " but Location is empty");
                    else
                        LogEarly().LogInfo("Preloaded " + kv.Key + " -> " + asm.Location);
                }
                catch (Exception ex)
                {
                    LogEarly().LogWarning("Preload " + kv.Key + " failed: " + ex.Message);
                }
            }
        }

        static void OnAssemblyLoad(object sender, AssemblyLoadEventArgs args)
        {
            try
            {
                if (args.LoadedAssembly.GetName().Name == "RoslynCsCompiler")
                    TryPatchRoslyn();
                if (args.LoadedAssembly.GetName().Name == "EmpyrionScripting")
                    TryPatchScriptResolve();
            }
            catch { }
        }

        static void TryPatchRoslyn()
        {
            if (RoslynPatched) return;
            Type referenceType = null;
            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < loaded.Length && referenceType == null; i++)
                referenceType = loaded[i].GetType("RoslynCSharp.Compiler.AssemblyReference");
            if (referenceType == null) return;
            MethodInfo target = null;
            MethodInfo[] methods = referenceType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            for (int i = 0; i < methods.Length; i++)
            {
                if (methods[i].Name != "FromNameOrFile") continue;
                target = methods[i];
                break;
            }
            if (target == null)
            {
                RoslynPatched = true;
                LogEarly().LogWarning("RoslynCsCompiler has no FromNameOrFile.");
                return;
            }
            Harmony harmony = new Harmony("dev.hullwalker.roslyn");
            harmony.Patch(target,
                prefix: new HarmonyMethod(typeof(HullwalkerPlugin), "GuardRoslynReference"),
                finalizer: new HarmonyMethod(typeof(HullwalkerPlugin), "FinalizeRoslynReference"));
            RoslynPatched = true;
            LogEarly().LogInfo("Guarding Roslyn against assemblies with an empty Location.");
        }

        static void TryPatchScriptResolve()
        {
            if (ScriptResolvePatched) return;
            Type compiler = null;
            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < loaded.Length && compiler == null; i++)
                compiler = loaded[i].GetType("EmpyrionScripting.CsCompiler.CsCompiler");
            if (compiler == null) return;
            MethodInfo target = compiler.GetMethod("CurrentDomain_AssemblyResolve", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (target == null)
            {
                ScriptResolvePatched = true;
                return;
            }
            new Harmony("dev.hullwalker.resolve").Patch(target, prefix: new HarmonyMethod(typeof(HullwalkerPlugin), "SupplyScriptAssembly"));
            ScriptResolvePatched = true;
            LogEarly().LogInfo("EmpyrionScripting resolve will use the already loaded assembly.");
        }

        // Ship gravity (experiment): postfix on the game's per-entity gravity update, so
        // the physics step that follows already pulls toward the deck. Patched only
        // once the method was found by shape (see GravityBind) and only if
        // General/Experimental.ShipGravity is on.
        static MethodBase gravityPatchedMethod;
        static bool PatchGravity(MethodBase target)
        {
            if (target == null) return false;
            if (gravityPatchedMethod == target) return true;
            try
            {
                new Harmony("dev.hullwalker.shipgravity").Patch(target, postfix: new HarmonyMethod(typeof(HullwalkerPlugin), "GravityPostfix"));
                gravityPatchedMethod = target;
                return true;
            }
            catch (Exception ex)
            {
                LogEarly().LogWarning("Ship gravity: could not patch " + target.DeclaringType + "." + target.Name + ": " + ex.Message);
                return false;
            }
        }

        static void GravityPostfix(object __0)
        {
            try { GravityOverride(__0); }
            catch { }
        }

        // EmpyrionScripting's handler LoadFroms <mod>\System.Memory.dll. That file is not
        // in the mod. BepInEx already loaded System.Memory from its core folder, and its
        // Harmony LoadFrom hook throws FileNotFoundException on the missing path.
        static bool SupplyScriptAssembly(ResolveEventArgs args, ref Assembly __result)
        {
            if (args == null || string.IsNullOrEmpty(args.Name)) return true;
            string name;
            try { name = new AssemblyName(args.Name).Name; }
            catch { return true; }

            Assembly have = FindLoaded(name);
            if (have != null)
            {
                __result = have;
                return false;
            }

            string path = ProbeDll(name);
            if (!string.IsNullOrEmpty(path))
            {
                __result = LoadNoted(path);
                return false;
            }

            EnsureIndex();
            string scripting;
            if (ModDlls != null && ModDlls.TryGetValue("EmpyrionScripting", out scripting))
            {
                string beside = Path.Combine(Path.GetDirectoryName(scripting), name + ".dll");
                if (!File.Exists(beside))
                {
                    if (Noted.Add(name))
                        LogEarly().LogWarning(name + " is not loaded and not on disk. EmpyrionScripting's LoadFrom would throw.");
                    __result = null;
                    return false;
                }
            }
            return true;
        }

        static Assembly FindLoaded(string name)
        {
            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < loaded.Length; i++)
            {
                try
                {
                    if (string.Equals(loaded[i].GetName().Name, name, StringComparison.OrdinalIgnoreCase))
                        return loaded[i];
                }
                catch { }
            }
            return null;
        }

        static string ProbeDll(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string file = name + ".dll";
            string install = InstallRoot();
            string[] dirs = new string[]
            {
                Path.Combine(Paths.BepInExRootPath, "core"),
                Path.Combine(Paths.GameRootPath ?? "", "Empyrion_Data", "Managed"),
                Path.Combine(install ?? "", "Client", "Empyrion_Data", "Managed"),
                Path.Combine(install ?? "", "Empyrion_Data", "Managed")
            };
            for (int i = 0; i < dirs.Length; i++)
            {
                if (string.IsNullOrEmpty(dirs[i])) continue;
                string path = Path.Combine(dirs[i], file);
                if (File.Exists(path)) return path;
            }
            return null;
        }

        static string PendingRoslynName;

        static string SimpleName(string requested)
        {
            if (string.IsNullOrEmpty(requested)) return requested;
            int comma = requested.IndexOf(',');
            string simple = comma > 0 ? requested.Substring(0, comma).Trim() : requested.Trim();
            if (simple.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                simple = Path.GetFileNameWithoutExtension(simple);
            return simple;
        }

        static string FindDll(string simple)
        {
            if (string.IsNullOrEmpty(simple)) return null;
            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < loaded.Length; i++)
            {
                if (loaded[i].IsDynamic) continue;
                if (!string.Equals(loaded[i].GetName().Name, simple, StringComparison.OrdinalIgnoreCase)) continue;
                string location = null;
                try { location = loaded[i].Location; }
                catch { location = null; }
                if (!string.IsNullOrEmpty(location) && File.Exists(location)) return location;
            }
            string managed = Path.Combine(Paths.GameRootPath, "Empyrion_Data", "Managed", simple + ".dll");
            if (File.Exists(managed)) return managed;
            string parent = Path.GetDirectoryName(Paths.GameRootPath);
            if (!string.IsNullOrEmpty(parent))
            {
                managed = Path.Combine(parent, "Empyrion_Data", "Managed", simple + ".dll");
                if (File.Exists(managed)) return managed;
            }
            try
            {
                string core = Path.Combine(Paths.BepInExRootPath, "core", simple + ".dll");
                if (File.Exists(core)) return core;
            }
            catch { }
            EnsureIndex();
            string indexed;
            if (ModDlls != null && ModDlls.TryGetValue(simple, out indexed) && File.Exists(indexed))
                return indexed;
            return null;
        }

        static bool GuardRoslynReference(object[] __args, ref object __result)
        {
            if (InRoslynGuard) return true;
            InRoslynGuard = true;
            try
            {
                string requested = __args != null && __args.Length > 0 ? __args[0] as string : null;
                PendingRoslynName = requested;
                if (!string.IsNullOrEmpty(requested) && File.Exists(requested))
                {
                    object direct = NewFileReference(requested);
                    if (direct != null) { __result = direct; return false; }
                    return true;
                }
                string path = FindDll(SimpleName(requested));
                if (string.IsNullOrEmpty(path)) return true;
                object made = NewFileReference(path);
                if (made == null) return true;
                __result = made;
                return false;
            }
            catch (Exception ex)
            {
                try { LogEarly().LogWarning("Roslyn guard: " + ex.Message); }
                catch { }
                return true;
            }
            finally
            {
                InRoslynGuard = false;
            }
        }

        // The original method throws when an assembly has no file. Point it at the
        // real DLL (UnityEngine.CoreModule.dll lives in Managed). Never substitute
        // mscorlib for a Unity module: that is what dropped Color and Debug.
        static Exception FinalizeRoslynReference(Exception __exception, ref object __result)
        {
            if (__exception == null) return null;
            try
            {
                string simple = SimpleName(PendingRoslynName);
                string path = FindDll(simple);
                if (!string.IsNullOrEmpty(path))
                {
                    object made = NewFileReference(path);
                    if (made != null)
                    {
                        __result = made;
                        LogEarly().LogInfo("Roslyn file reference " + simple);
                        return null;
                    }
                }
                LogEarly().LogWarning("Roslyn skipped " + simple + " (no AssemblyReference).");
            }
            catch (Exception ex)
            {
                try { LogEarly().LogWarning("Roslyn finalizer: " + ex.Message); }
                catch { }
            }
            return null;
        }

        static object NewFileReference(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            Type wrapper = FindRoslynType("RoslynCSharp.Compiler.AssemblyReference");
            if (wrapper == null) return null;

            Type fileType = FindRoslynType("RoslynCSharp.Compiler.AssemblyReferenceFromFile");
            if (fileType == null) fileType = FindRoslynTypeEnding(wrapper.Assembly, "FromFile");
            object inner = fileType == null ? null : InvokeStringCtor(fileType, path);
            if (inner != null)
            {
                object bare = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(wrapper);
                FieldInfo[] fields = wrapper.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                bool set = false;
                for (int i = 0; i < fields.Length; i++)
                {
                    if (!fields[i].FieldType.IsInstanceOfType(inner)) continue;
                    fields[i].SetValue(bare, inner);
                    set = true;
                }
                if (set) return bare;
            }

            // Last resort. A real path takes the file branch and does not read Assembly.Location.
            ConstructorInfo[] ctors = wrapper.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            for (int i = 0; i < ctors.Length; i++)
            {
                ParameterInfo[] parameters = ctors[i].GetParameters();
                if (parameters.Length != 2 || parameters[0].ParameterType != typeof(string)) continue;
                if (!typeof(AppDomain).IsAssignableFrom(parameters[1].ParameterType)) continue;
                try { return ctors[i].Invoke(new object[] { path, AppDomain.CurrentDomain }); }
                catch (Exception ex)
                {
                    try { LogEarly().LogWarning("Roslyn path ctor: " + (ex.InnerException != null ? ex.InnerException.Message : ex.Message)); }
                    catch { }
                }
            }
            return null;
        }

        static bool RoslynShapeNoted;

        static void NoteRoslynShape(Type wrapper, string why)
        {
            if (RoslynShapeNoted) return;
            RoslynShapeNoted = true;
            try
            {
                var sb = new System.Text.StringBuilder();
                sb.Append("Roslyn shape (").Append(why).Append("): ");
                ConstructorInfo[] ctors = wrapper.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < ctors.Length; i++)
                {
                    ParameterInfo[] parameters = ctors[i].GetParameters();
                    sb.Append("ctor(");
                    for (int p = 0; p < parameters.Length; p++)
                    {
                        if (p > 0) sb.Append(',');
                        sb.Append(parameters[p].ParameterType.Name);
                    }
                    sb.Append(") ");
                }
                Type[] types;
                try { types = wrapper.Assembly.GetTypes(); }
                catch (ReflectionTypeLoadException ex) { types = ex.Types; }
                int listed = 0;
                if (types != null)
                {
                    for (int i = 0; i < types.Length && listed < 12; i++)
                    {
                        if (types[i] == null || types[i].Name.IndexOf("AssemblyReference", StringComparison.Ordinal) < 0) continue;
                        sb.Append(types[i].Name).Append(' ');
                        listed++;
                    }
                }
                LogEarly().LogWarning(sb.ToString());
            }
            catch { }
        }

        static object InvokeStringCtor(Type type, string path)
        {
            ConstructorInfo[] ctors = type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            for (int i = 0; i < ctors.Length; i++)
            {
                ParameterInfo[] parameters = ctors[i].GetParameters();
                if (parameters.Length != 1 || parameters[0].ParameterType != typeof(string)) continue;
                try { return ctors[i].Invoke(new object[] { path }); }
                catch { return null; }
            }
            return null;
        }

        static Type FindRoslynType(string fullName)
        {
            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < loaded.Length; i++)
            {
                Type type = loaded[i].GetType(fullName);
                if (type != null) return type;
            }
            return null;
        }

        static Type FindRoslynTypeEnding(Assembly assembly, string suffix)
        {
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types; }
            if (types == null) return null;
            for (int i = 0; i < types.Length; i++)
            {
                if (types[i] != null && types[i].Name.EndsWith(suffix, StringComparison.Ordinal))
                    return types[i];
            }
            return null;
        }

        void Awake()
        {
            Enabled = Config.Bind("General", "Enabled", true, "Master switch. The toggle key flips this at runtime.");
            ShowLabel = Config.Bind("General", "ShowLabel", true, "Bar above the hotbar.");
            ToggleKey = Config.Bind("General", "ToggleKey", new KeyboardShortcut(KeyCode.F9), "Hull lock. F8 is Empyrion's FPS counter.");
            StickDistance = Config.Bind("General", "StickDistance", 2.0f, "How far under the pivot still counts as standing on the hull.");
            MissFrames = Config.Bind("General", "MissFrames", 8, "Frames in a row with none of the vessel under you (walked or jumped off the edge) before the lock lets go.");
            LeaveHeight = Config.Bind("Detach", "LeaveHeight", 4.0f, "Metres above standing height, over the deck, that count as leaving the vessel (jetpack, big jump).");
            JumpGraceSeconds = Config.Bind("Detach", "JumpGraceSeconds", 1.5f, "Seconds you may stay airborne above the deck (higher than StickDistance) before the lock lets go.");
            TeleportDistance = Config.Bind("Detach", "TeleportDistance", 8.0f, "A one-frame jump of the view this far beyond the ship's own motion (warp, respawn, server snap) detaches you.");
            RegroundFrames = Config.Bind("Detach", "RegroundFrames", 4, "Frames standing steady on a deck before the lock engages again. Stops re-grabbing a ship you just left.");
            EdgeGuard = Config.Bind("General", "EdgeGuard", true, "Mag boots: while the lock is on you cannot walk, jump, fall or jetpack off the vessel (doors, ramps, stairs and lifts inside it still work). Press the toggle key to let go and leave. Teleports, respawns and warps still let go.");
            ShipGravity = Config.Bind("Experimental", "ShipGravity", false, "EXPERIMENT (1.5.2-proto+). While the boots are locked, the game's gravity on you points at the deck instead of world-down, and your body turns with the deck, so you can stand on a rolled or upside-down ship. Strength stays the game's (no gravity in space stays none). Off = 1.5.1 behaviour.");
            SuitFallbackRadius = Config.Bind("Body", "SuitFallbackRadius", 0.75f, "Only used when the camera is not inside your own character: how close (sideways, metres) a character must be under the camera to count as you. 0 = always use the camera.");
            Instance = this;
            if (!Enabled.Value)
                Logger.LogInfo("Lock is off (saved in dev.hullwalker.cfg). Press " + ToggleKey.Value + " to turn it on.");
            AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
            PreloadModDlls();
            try { TryPatchRoslyn(); }
            catch (Exception ex) { Logger.LogWarning("Roslyn patch failed: " + ex.Message); }
            try { TryPatchScriptResolve(); }
            catch (Exception ex) { Logger.LogWarning("Resolve patch failed: " + ex.Message); }
            Logger.LogInfo("Hullwalker 1.5.7-proto loaded. Stand on a vessel. " + ToggleKey.Value + " toggles.");
            HookCamera();
        }

        static bool CameraHooked;
        static bool HookAnnounced;
        static int LastHookFrame;

        // Empyrion does not call Update on the BepInEx object. The camera still renders.
        static void HookCamera()
        {
            if (CameraHooked) return;
            Camera.onPreRender += OnCamera;
            CameraHooked = true;
            LogEarly().LogInfo("Camera hook installed.");
        }

        static void OnCamera(Camera cam)
        {
            if (cam == null) return;
            if (Camera.main != null && cam != Camera.main) return;
            if (Time.frameCount == LastHookFrame) return;
            LastHookFrame = Time.frameCount;
            if (!HookAnnounced)
            {
                HookAnnounced = true;
                LogEarly().LogInfo("Camera hook live.");
            }
            Tick();
            TickLate();
        }

        // 1.5.5: writes ship gravity in every physics step (on the player body).
        public class GravityStep : MonoBehaviour
        {
            void FixedUpdate() { PhysicsStepWrite(); }
        }

        static bool AttachStepper(GameObject go)
        {
            try
            {
                if (go == null) return false;
                if (go.GetComponent<GravityStep>() == null) go.AddComponent<GravityStep>();
                return true;
            }
            catch (Exception ex) { LogEarly().LogWarning("Ship gravity: physics-step writer not added (" + ex.Message + "); per-frame writes only."); return false; }
        }

        public class Runner : MonoBehaviour
        {
            void OnGUI()
            {
                TickGui();
            }
        }

        static void Tick()
        {
            RememberCamera();
            if (!Pressed(ToggleKey.Value.MainKey)) return;
            // 1.5.4: free and next to a vessel face (ShipGravity on): F9 grabs it.
            if (Enabled.Value && !attached && GrabNow(ToggleKey.Value + " while free")) return;
            Enabled.Value = !Enabled.Value;
            try { if (Instance != null) Instance.Config.Save(); }
            catch (Exception ex) { LogEarly().LogWarning("Could not save the toggle: " + ex.Message); }
            LogEarly().LogInfo(Enabled.Value ? "Lock on (saved)" : "Lock off (saved)");
            if (!Enabled.Value) Detach("toggled off");
            else GrabNow(ToggleKey.Value + " switched the lock on");
        }

        static bool Pressed(KeyCode key)
        {
            try { if (Input.GetKeyDown(key)) return true; }
            catch { }
            try
            {
                Type keyboard = Type.GetType("UnityEngine.InputSystem.Keyboard, Unity.InputSystem");
                if (keyboard == null) return false;
                object current = keyboard.GetProperty("current").GetValue(null, null);
                if (current == null) return false;
                string prop = null;
                if (key >= KeyCode.F1 && key <= KeyCode.F12) prop = "f" + ((int)key - (int)KeyCode.F1 + 1) + "Key";
                if (prop == null) return false;
                object control = current.GetType().GetProperty(prop).GetValue(current, null);
                if (control == null) return false;
                object down = control.GetType().GetProperty("wasPressedThisFrame").GetValue(control, null);
                return down is bool && (bool)down;
            }
            catch { return false; }
        }

        // ---------------------------------------------------------------
        // 1.5.x deck lock core. Order per frame (camera pre-render):
        //   1. teleport / vessel-gone checks
        //   2. carry the body by the ship's motion, unless the game already did
        //   3. probe the deck under the final position; count misses / air time
        //   4. detach when off the edge, too high, airborne too long, or teleported;
        //      with EdgeGuard on, hold the body on the hull instead (only teleport,
        //      warp, respawn, vessel gone and the toggle key let go)
        //   5. while detached, lock only after RegroundFrames steady frames on a deck
        // ---------------------------------------------------------------

        static int lastSupport = 2;
        static int lastSupportRaw = 2;
        static Vector3 deckHitNormal = Vector3.up;
        static int carryMode; // 0 undecided, 1 game already carries, -1 Hullwalker carries
        static float airTime;
        static int groundFrames;
        static float groundHeight = -1f;
        static Transform groundShip;
        static bool needBootMeasure;
        static int originKind = -1; // 0 camera, 1 local body
        static int lastOriginKind = -1;
        static string lastDetach;
        static Vector3 safeLocal;      // last body position (ship-local) over this vessel
        static bool haveSafe;
        static float alertUntil = -1f;
        static float nextAlertLog = -1f;
        static int guardHolds;

        static bool Guarding() { return EdgeGuard != null && EdgeGuard.Value; }

        static void TickLate()
        {
            GravityUpright();
            if (!Enabled.Value)
            {
                if (attached) Detach("toggled off");
                SetStatus("HULLWALKER off (" + ToggleKey.Value + ")");
                Paint();
                return;
            }

            if (!ResolvePlayer())
            {
                SetStatus("HULLWALKER: no local avatar yet");
                Paint();
                return;
            }
            RefreshOwn();

            Camera cam = Camera.main;
            Transform view = cam != null ? cam.transform : player;
            // 1.5.3: what moves with you. The game's player body (RbCtrlCharacter) when it
            // is found, else the camera as before. The camera rig can sit outside the body
            // and is re-placed by the game, so its motion is not yours.
            Transform track = TrackPoint(view);

            if (attached && ship == null) Detach("vessel gone");

            if (attached && ship != null && view != null)
            {
                bool seated = Seated(view);
                Quaternion shipDelta = ship.rotation * Quaternion.Inverse(prevShipRot);
                Vector3 shipMotion = ShipShift(track.position, shipDelta);
                Vector3 viewDelta = haveView ? track.position - lastView : Vector3.zero;

                // A warp, respawn or server snap moves the view far more than the ship did.
                float tele = Mathf.Max(TeleportDistance.Value, 2f);
                if (haveView && !seated && (viewDelta - shipMotion).sqrMagnitude > tele * tele
                    && viewDelta.sqrMagnitude > tele * tele)
                {
                    Detach("teleport " + viewDelta.magnitude.ToString("0.0") + " m");
                }
                else if (haveView && !seated && shipMotion.sqrMagnitude >= 400f
                    && (viewDelta - shipMotion).sqrMagnitude > tele * tele)
                {
                    // The vessel jumped (warp, server move) and left you where you stand.
                    Detach("vessel jumped " + shipMotion.magnitude.ToString("0") + " m");
                }
                else if (!seated && shipMotion.sqrMagnitude < 400f && lastSupport > 0)
                {
                    // Carry only while the last deck probe still found this vessel
                    // under you. Off the edge nothing is carried, even before the
                    // MissFrames count runs out, so there is no drag.
                    float share = CarryShare(viewDelta, shipMotion);
                    if (share > 0f)
                    {
                        Transform body = Ride(view);
                        if (body != null) Carry(body, BodyShift(body.position, shipDelta) * share);
                    }
                }
            }

            if (attached && ship != null && view != null && !Seated(view))
            {
                float height;
                Vector3 point;
                Vector3 origin = BodyPoint();
                int support = ProbeDeck(origin, out height, out point);
                lastSupport = support;
                lastSupportRaw = support;
                bool inside = support < 2 && InsideHull(origin);
                if (support == 2)
                {
                    misses = 0;
                    airTime = 0f;
                    if (needBootMeasure || originKind != lastOriginKind)
                    {
                        bootHeight = Mathf.Clamp(height, 0f, originKind == 1 ? BodyBootMax : 2.4f);
                        needBootMeasure = false;
                        lastOriginKind = originKind;
                    }
                    else
                    {
                        Transform body = Ride(view);
                        if (body != null) HoldDeck(body, height);
                    }
                    // 1.5.4: the guard's safe spot only on ground you can stand on (not the
                    // steep part of a rounded or sloped block you are sliding down)
                    Collider steepCol = null;
                    float steepDeg = 0f;
                    bool steep = Guarding() && SteepUnder(origin, out steepCol, out steepDeg);
                    if (steep) GuardSteep(view, steepCol, steepDeg);
                    else
                    {
                        steepFrames = 0;
                        if (Vector3.Dot(deckHitNormal, DeckUp()) >= 0.7f) RememberSafe(view);
                    }
                }
                else if (inside)
                {
                    // Lift shaft, hangar, jetpack under a roof: this vessel is both
                    // above and below you, so you are still aboard.
                    misses = 0;
                    airTime = 0f;
                    lastSupport = 1;
                    RememberSafe(view);
                }
                else if (support == 1)
                {
                    misses = 0;
                    airTime += Time.unscaledDeltaTime;
                    float limit = bootHeight + Mathf.Max(LeaveHeight.Value, StickDistance.Value);
                    if (Guarding())
                    {
                        // Mag boots: over the deck you may jump and jetpack, but not
                        // rise more than LeaveHeight off an open deck.
                        if (height > limit) HoldDown(view, height - limit);
                    }
                    else if (height > limit)
                        Detach("left the deck (" + (height - bootHeight).ToString("0.0") + " m up)");
                    else if (airTime > Mathf.Max(JumpGraceSeconds.Value, 0.1f))
                        Detach("airborne " + airTime.ToString("0.0") + " s");
                }
                else if (Guarding())
                {
                    // 1.5.3: with the edge guard on, walking off never lets go. Held, or
                    // kept locked when it cannot push you back; only F9 (or a teleport,
                    // warp, respawn, vessel gone, a real other vessel) releases.
                    string why;
                    int g = GuardEdge(view, origin, out why);
                    misses = 0;
                    if (g == 1 || g == 2) lastSupport = 1;
                    else if (g == 0) { lastSupport = 0; GuardCannot(why, origin); }
                }
                else if (attached)
                {
                    misses++;

                    if (misses >= Mathf.Max(MissFrames.Value, 1))
                    {
                        LogEarly().LogInfo("Deck probe: " + DescribeBelow(origin));
                        Detach("stepped off");
                    }
                }
            }

            if (attached && ship != null && view != null && !Seated(view))
            {
                GrabCheck(lastSupportRaw);
                if (attached && ship != null) TryCeilingTransfer(view, lastSupportRaw);
                if (attached && ship != null) TunnelGuard(view);
            }
            else haveTunnelPrev = false;

            if (!attached || ship == null)
            {
                if (!TrySampleHull() && !TryContactGrab(view))
                    SetStatus(lastDetach != null ? "HULLWALKER free (" + lastDetach + ")" : "HULLWALKER searching");
            }

            ShipGravityTick(view);

            if (attached && ship != null)
            {
                prevShipRot = ship.rotation;
                prevShipPos = ship.position;
                SetStatus(Alerting()
                    ? "Mag boots engaged \u2014 press " + ToggleKey.Value + " to disengage and leave the hull"
                    : "HULLWALKER boots  " + ship.name);
            }
            if (track != null)
            {
                lastView = track.position;
                haveView = true;
            }
            SampleVertical(view);
            Paint();
        }

        // How much of the ship's motion Hullwalker should add this frame (0..1).
        // Above ~30 m/s the ship's step is much larger than any walking step, so the
        // frame's view motion shows clearly whether the game (or network smoothing)
        // already carried you: moved over 70% of the ship's step along its path -> 0,
        // under 30% -> 1, in between -> the missing share. Below that speed walking would blur the
        // answer, so the last clear answer is kept (Hullwalker carries until the
        // game has been seen carrying).
        static float CarryShare(Vector3 viewDelta, Vector3 shipMotion)
        {
            if (!haveView) return 1f;
            float dt = Mathf.Max(Time.unscaledDeltaTime, 0.0001f);
            float s2 = shipMotion.sqrMagnitude;
            if (s2 < 0.0001f) return carryMode == 1 ? 0f : 1f;
            if (s2 < 900f * dt * dt) return carryMode == 1 ? 0f : 1f;
            // Only the part of the view's motion along the ship's step counts, so a
            // step up a stair or the game pressing you onto the floor does not.
            float along = Vector3.Dot(viewDelta, shipMotion) / s2;
            int before = carryMode;
            float share;
            if (along > 0.7f) { carryMode = 1; share = 0f; }
            else if (along < 0.3f) { carryMode = -1; share = 1f; }
            else share = 1f - Mathf.Clamp(along, 0f, 1f);
            if (carryMode != before && carryMode != 0)
                LogEarly().LogInfo(carryMode == 1 ? "Game is carrying the view; Hullwalker stands by." : "Game is not carrying the view; Hullwalker carries.");
            return share;
        }

        static bool Alerting() { return attached && Time.unscaledTime < alertUntil; }

        static void RememberSafe(Transform view)
        {
            if (ship == null) return;
            Transform body = Ride(view);
            if (body == null) return;
            safeLocal = ship.InverseTransformPoint(body.position);
            haveSafe = true;
        }

        static void Alert(string what) { Alert(what, Vector3.zero, false); }
        static void Alert(string what, Vector3 origin) { Alert(what, origin, true); }
        static void Alert(string what, Vector3 origin, bool describe)
        {
            guardHolds++;
            float now = Time.unscaledTime;
            alertUntil = now + 2.5f;
            if (now >= nextAlertLog)
            {
                nextAlertLog = now + 5f;
                LogEarly().LogInfo("Edge guard: " + what + " (" + ToggleKey.Value + " lets go)." + (describe ? " Nothing of the vessel under you; below: " + DescribeBelow(origin) : ""));
            }
        }

        // EdgeGuard, nothing of this vessel under the feet. Still over the vessel
        // (a hole in the floor, a gap, a hangar) -> fine. Stepped onto another vessel
        // (a docked ship) -> let go so that one locks. Otherwise push the body back to
        // the last spot over this vessel, keeping any height it has.
        // 0 = could not hold (why), 1 = still over this vessel, 2 = pushed back, 3 = let go
        // (stepped onto another real vessel, or far from this one).
        static int GuardEdge(Transform view, Vector3 origin, out string why)
        {
            why = null;
            Transform body = Ride(view);
            if (ship == null) { why = "no vessel"; return 0; }
            if (body == null) { why = "no movable body (camera not under a character, no RbCtrlCharacter found)"; return 0; }
            Vector3 up = DeckUp();
            // 1.5.4: "still over the vessel" only with ground you can stand on (normal
            // within 60 deg of the deck's up) within LeaveHeight + 2 m. The steep side of a
            // rounded or sloped hull block below you is the edge, not the deck (1.5.3
            // counted any part of the vessel up to 60 m below and let you slide off).
            if (WalkableBelow(origin, up)) return 1;
            Transform other;
            Vector3 p, n;
            float h;
            if (ProbeGround(origin, out other, out p, out n, out h) && other != null && !SameVessel(other) && IsEntity(other))
            {
                Detach("stepped onto " + other.name);
                return 3;
            }
            if (!haveSafe) { why = "no safe spot recorded on " + ship.name + " yet"; return 0; }
            Vector3 safeWorld = ship.TransformPoint(safeLocal);
            float far = Vector3.Distance(body.position, safeWorld);
            if (far > 60f)
            {
                Detach("far from the vessel (" + far.ToString("0") + " m)");
                return 3;
            }
            Vector3 local = ship.InverseTransformPoint(body.position);
            Vector3 nl = deckNormalLocal.sqrMagnitude > 0.01f ? deckNormalLocal.normalized : Vector3.up;
            float hNow = Vector3.Dot(local, nl);
            float hSafe = Vector3.Dot(safeLocal, nl);
            Vector3 target = safeLocal + nl * (Mathf.Max(hNow, hSafe) - hSafe);
            SafeShift(body, ship.TransformPoint(target) - body.position, "edge guard push-back");
            Alert("held you on " + ship.name, origin);
            return 2;
        }

        static float nextCannotLog = -1f;
        static void GuardCannot(string why, Vector3 origin)
        {
            float now = Time.unscaledTime;
            alertUntil = now + 2.5f;
            if (now < nextCannotLog) return;
            nextCannotLog = now + 5f;
            LogEarly().LogWarning("Edge guard: could not hold you (" + why + "); lock kept, " + ToggleKey.Value + " lets go. Below: " + DescribeBelow(origin));
        }

        static void HoldDown(Transform view, float excess)
        {
            Transform body = Ride(view);
            if (body == null) return;
            if (!VerticalOk(-1)) return; // 1.5.5: never down right after a lift
            lastDropTime = Time.unscaledTime;
            holdsDown++;
            SafeShift(body, -DeckUp() * excess, "hold-down");
            Alert("held you down on " + ship.name);
        }

        // What is under the feet, for the log when the lock lets go.
        static string DescribeBelow(Vector3 origin)
        {
            try
            {
                Vector3 up = DeckUp();
                int n = Physics.RaycastNonAlloc(origin + up * 0.5f, -up, hits, 8f, ~0, QueryTriggerInteraction.Collide);
                float best = float.MaxValue;
                int bi = -1;
                for (int i = 0; i < n; i++)
                {
                    Collider c = hits[i].collider;
                    if (c == null || c is CharacterController || IsLocalCollider(c)) continue;
                    if (hits[i].distance < best) { best = hits[i].distance; bi = i; }
                }
                if (bi < 0) return "nothing within 8 m below (ship " + (ship != null ? ship.name : "-") + ")";
                Collider hc = hits[bi].collider;
                Transform root = HullRoot(hc);
                return hc.name + " [" + hc.GetType().Name + ", layer " + hc.gameObject.layer + (hc.isTrigger ? ", trigger" : "") + "] "
                    + best.ToString("0.00") + " m below, face " + Vector3.Angle(hits[bi].normal, up).ToString("0") + " deg off the deck's up, vessel " + (root != null ? root.name : "none") + " (" + RootHow(hc) + ", same vessel: " + (root != null && SameVessel(root)) + ")"
                    + ", locked to " + (ship != null ? ship.name : "-") + ", body " + (Ride(Camera.main != null ? Camera.main.transform : player) != null ? "movable" : "NOT movable") + ", safe spot " + (haveSafe ? "yes" : "no");
            }
            catch (Exception ex) { return "probe failed: " + ex.Message; }
        }

        static bool HitsVesselWide(Vector3 from, Vector3 dir, float reach)
        {
            if (HitsVessel(from, dir, reach, true)) return true;
            Vector3 a, b;
            Tangents(dir, out a, out b);
            return HitsVessel(from + a * 0.35f, dir, reach, true) || HitsVessel(from - a * 0.35f, dir, reach, true)
                || HitsVessel(from + b * 0.35f, dir, reach, true) || HitsVessel(from - b * 0.35f, dir, reach, true);
        }

        // 1.5.4: standing on a face steeper than 45 deg (the outer part of a rounded or
        // sloped block) means sliding off the hull. Checked with a plain ray straight down
        // (face normal, not a sphere's edge normal) for 6 frames in a row, then pushed
        // back to the last spot you could stand on.
        static int steepFrames;
        static bool SteepUnder(Vector3 origin, out Collider hc, out float deg)
        {
            Vector3 up = DeckUp();
            int n = Physics.RaycastNonAlloc(origin + up * 0.5f, -up, hits, 0.5f + bootHeight + 1.0f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue; Vector3 nrm = up; hc = null;
            for (int i = 0; i < n; i++)
            {
                Collider c = hits[i].collider;
                if (c == null || IsLocalCollider(c) || InOwnBody(hits[i])) continue;
                if (hits[i].distance <= 0f && hits[i].point == Vector3.zero) continue;
                Transform root = HullRoot(c);
                if (root == null || !SameVessel(root)) continue;
                if (hits[i].distance < best) { best = hits[i].distance; nrm = hits[i].normal; hc = c; }
            }
            deg = Vector3.Angle(nrm, up);
            return hc != null && Vector3.Dot(nrm, up) < 0.7f;
        }

        static void GuardSteep(Transform view, Collider hc, float deg)
        {
            if (++steepFrames < 6) return;
            Transform body = Ride(view);
            if (body == null || !haveSafe || ship == null) return;
            Vector3 local = ship.InverseTransformPoint(body.position);
            Vector3 nl = deckNormalLocal.sqrMagnitude > 0.01f ? deckNormalLocal.normalized : Vector3.up;
            float hNow = Vector3.Dot(local, nl), hSafe = Vector3.Dot(safeLocal, nl);
            // 1.5.5: only when the steep face takes you down (sliding off a rounded or sloped
            // edge). Climbing or standing on a sloped block on the deck is not leaving.
            if (hNow > hSafe - 0.25f) return;
            lastSteepPush = Time.unscaledTime;
            lastLiftTime = Time.unscaledTime;
            steepPushes++;
            Vector3 target = safeLocal + nl * Mathf.Max(0f, hNow - hSafe);
            SafeShift(body, ship.TransformPoint(target) - body.position, "edge guard push-back (steep face)");
            Alert("held you on " + ship.name + " (" + ColliderText(hc) + " is " + deg.ToString("0") + " deg steep)");
        }

        static bool WalkableBelow(Vector3 origin, Vector3 up)
        {
            float reach = 0.3f + bootHeight + Mathf.Max(LeaveHeight.Value, StickDistance.Value) + 2f;
            Vector3 a, b;
            Tangents(up, out a, out b);
            for (int k = 0; k < 5; k++)
            {
                Vector3 from = origin + up * 0.3f;
                if (k == 1) from += a * 0.35f; else if (k == 2) from -= a * 0.35f; else if (k == 3) from += b * 0.35f; else if (k == 4) from -= b * 0.35f;
                int n = Physics.RaycastNonAlloc(from, -up, hits, reach, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    Collider c = hits[i].collider;
                    if (c == null || IsLocalCollider(c) || InOwnBody(hits[i])) continue;
                    if (hits[i].distance <= 0f && hits[i].point == Vector3.zero) continue;
                    if (Vector3.Dot(hits[i].normal, up) < 0.7f) continue;
                    Transform root = HullRoot(c);
                    if (root != null && SameVessel(root)) return true;
                }
            }
            return false;
        }

        static void Tangents(Vector3 up, out Vector3 a, out Vector3 b)
        {
            a = Vector3.Cross(up, Vector3.forward);
            if (a.sqrMagnitude < 0.01f) a = Vector3.Cross(up, Vector3.right);
            a = a.normalized;
            b = Vector3.Cross(up, a).normalized;
        }

        // True when this vessel is both above and below the point: inside the hull.
        static bool InsideHull(Vector3 origin)
        {
            Vector3 up = DeckUp();
            return HitsVessel(origin + up * 0.3f, up, 40f) && HitsVessel(origin + up * 0.3f, -up, 40f);
        }

        static bool HitsVessel(Vector3 from, Vector3 dir, float reach) { return HitsVessel(from, dir, reach, false); }
        static bool HitsVessel(Vector3 from, Vector3 dir, float reach, bool meshToo)
        {
            int n = Physics.RaycastNonAlloc(from, dir, hits, reach, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = hits[i].collider;
                if (c == null || (!meshToo && IsMeshHull(c)) || IsLocalCollider(c)) continue;
                Transform root = HullRoot(c);
                if (root != null && SameVessel(root)) return true;
            }
            return false;
        }

        static void SetStatus(string next)
        {
            status = next;
            if (loggedStatus == next) return;
            loggedStatus = next;
            LogEarly().LogInfo(next);
        }

        static bool ResolvePlayer()
        {
            Camera cam = Camera.main;
            if (cam == null) return false;
            if (player != cam.transform)
            {
                player = cam.transform;
                loggedMiss = false;
                haveView = false;
                Detach("camera");
                LogEarly().LogInfo("Tracking the camera.");
            }
            return true;
        }

        // ---------------- local body (never another player) ----------------

        static Camera bodyCam;
        static Transform bodyCache;
        static int bodyFrame = -1000;
        static Transform bodyLogged;
        static bool bodyLoggedOnce;

        static Transform LocalBody()
        {
            Camera cam = Camera.main;
            if (cam == null) return null;
            Transform anchored = Anchor();
            if (anchored != null) { NoteBodySource(anchored, "RbCtrlCharacter"); return anchored; }
            int age = Time.frameCount - bodyFrame;
            if (bodyCam == cam && age >= 0)
            {
                if (bodyCache != null && age < 30) return bodyCache;
                if (bodyCache == null && age < 15) return null;
            }
            bodyCam = cam;
            bodyFrame = Time.frameCount;
            Transform own = OwnBody(cam);
            bool fromHierarchy = own != null;
            if (own == null) own = NearestTight(cam);
            bodyCache = own;
            NoteBodySource(own, fromHierarchy ? "camera hierarchy" : "tight fallback");
            if (own != bodyLogged || !bodyLoggedOnce)
            {
                bodyLogged = own;
                bodyLoggedOnce = true;
                if (own == null) LogEarly().LogInfo("Local body: none, using the camera.");
                else LogEarly().LogInfo("Local body: " + own.name + (fromHierarchy ? " (camera hierarchy)" : " (tight fallback)"));
            }
            return own;
        }

        // Your own character: the nearest ancestor of the camera that carries a
        // CharacterController or Animator. Without one, the highest ancestor whose
        // character meshes all sit within 3 m of the camera. The climb stops at any
        // parent that sits far from the camera, holds a second character (another
        // CharacterController or Animator), a ship, a huge mesh, or world colliders:
        // those are containers such as the playfield root, never "you".
        // Animator lives in UnityEngine.AnimationModule. Looked up by name so older
        // installers (csproj/build.sh without that reference) still compile updates.
        static Type animatorType;
        static bool animatorLooked;
        static Type AnimatorType()
        {
            if (!animatorLooked)
            {
                animatorLooked = true;
                animatorType = Type.GetType("UnityEngine.Animator, UnityEngine.AnimationModule", false);
                if (animatorType == null) animatorType = Type.GetType("UnityEngine.Animator, UnityEngine", false);
                if (animatorType == null) animatorType = Type.GetType("UnityEngine.Animator", false);
                if (animatorType == null)
                {
                    foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        try { animatorType = a.GetType("UnityEngine.Animator", false); } catch { }
                        if (animatorType != null) break;
                    }
                }
            }
            return animatorType;
        }

        static Transform OwnBody(Camera cam)
        {
            Vector3 eye = cam.transform.position;
            Type anim = AnimatorType();
            Transform best = null;
            Transform t = cam.transform.parent;
            for (int depth = 0; t != null && depth < 10; depth++)
            {
                if (IsShipPiece(t)) break;
                if (Vector3.Distance(t.position, eye) > 3f) break;
                if (t.GetComponentsInChildren<CharacterController>(true).Length > 1) break;
                if (anim != null && t.GetComponentsInChildren(anim, true).Length > 1) break;
                if (t.GetComponentsInChildren<Rigidbody>(true).Length > 1) break;
                Collider[] cols = t.GetComponentsInChildren<Collider>(true);
                bool world = cols.Length > 32;
                for (int i = 0; !world && i < cols.Length; i++)
                {
                    if (cols[i] == null || cols[i] is CharacterController || cols[i].isTrigger) continue;
                    if (Vector3.Distance(cols[i].transform.position, eye) > 3f) world = true;
                }
                if (world) break;
                SkinnedMeshRenderer[] skins = t.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                if (skins.Length > 24) break;
                bool container = false;
                bool any = false;
                for (int i = 0; i < skins.Length; i++)
                {
                    SkinnedMeshRenderer s = skins[i];
                    if (s == null) continue;
                    Vector3 c = s.transform.position;
                    if (s.enabled && s.gameObject.activeInHierarchy)
                    {
                        if (s.bounds.size.magnitude > 5f) { container = true; break; }
                        c = s.bounds.center;
                    }
                    if (Vector3.Distance(c, eye) > 3f) { container = true; break; }
                    any = true;
                }
                if (container) break;
                if (any) best = t;
                if (t.GetComponent<CharacterController>() != null || (anim != null && t.GetComponent(anim) != null))
                    return t == cam.transform ? null : t;
                if (t == t.root) break;
                t = t.parent;
            }
            if (best == cam.transform) return null;
            return best;
        }

        // Fallback when the camera is not inside a character: the nearest character
        // mesh almost straight under the camera (SuitFallbackRadius, default 0.75 m).
        static Transform NearestTight(Camera cam)
        {
            float radius = Mathf.Clamp(SuitFallbackRadius.Value, 0f, 2f);
            if (radius <= 0f) return null;
            Vector3 eye = cam.transform.position;
            SkinnedMeshRenderer[] meshes = FindObjectsOfType<SkinnedMeshRenderer>();
            Transform mesh = null;
            float bestD = radius;
            for (int i = 0; i < meshes.Length; i++)
            {
                SkinnedMeshRenderer skin = meshes[i];
                if (skin == null || !skin.enabled || !skin.gameObject.activeInHierarchy) continue;
                if (skin.bounds.size.magnitude > 5f) continue;
                Vector3 off = skin.bounds.center - eye;
                float up = Vector3.Dot(off, Vector3.up);
                if (up > 0.5f || up < -2.5f) continue;
                Vector3 flat = off - Vector3.up * up;
                float d = flat.magnitude;
                if (d < bestD)
                {
                    bestD = d;
                    mesh = skin.transform;
                }
            }
            if (mesh == null) return null;
            Transform top = mesh;
            while (top.parent != null && top.parent != top.root)
            {
                SkinnedMeshRenderer[] rs = top.parent.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                bool spill = rs.Length > 24;
                for (int i = 0; !spill && i < rs.Length; i++)
                {
                    if (rs[i] != null && Vector3.Distance(rs[i].transform.position, mesh.position) > 3f) spill = true;
                }
                if (spill) break;
                top = top.parent;
            }
            if (top == cam.transform) return null;
            return top;
        }

        static Vector3 BodyPoint()
        {
            Transform anchored = Anchor();
            if (anchored != null)
            {
                originKind = 1;
                return anchored.position;
            }
            Camera cam = Camera.main;
            Transform body = LocalBody();
            // 1.5.5: up to 8 m: a 3rd-person camera (V) sits 3-6 m behind or above you
            if (cam != null && body != null && Vector3.Distance(body.position, cam.transform.position) < AnchorFar)   // 1.5.6: zoomed out
            {
                originKind = 1;
                return body.position;
            }
            originKind = 0;
            if (cam != null) return cam.transform.position;
            return player != null ? player.position : Vector3.zero;
        }

        static bool IsLocalCollider(Collider col)
        {
            if (col == null) return true;
            if (col is CharacterController) return true; // players and NPCs, never a deck
            if (ownSet.Contains(col)) return true;       // 1.5.5: your own colliders, by instance
            Transform ct = col.transform;
            if (ownRoot != null && (ct == ownRoot || ct.IsChildOf(ownRoot))) return true;
            Transform body = bodyCache;
            if (body != null && (ct == body || ct.IsChildOf(body))) return true;
            Transform a = anchor;
            if (a != null && (ct == a || ct.IsChildOf(a))) return true;
            if (player != null && (ct == player || ct.IsChildOf(player))) return true;
            int l = col.gameObject.layer;
            if (ownLayers != 0 && l != 0 && (ownLayers & (1 << l)) != 0 && EntityAtOrAbove(ct) == null
                && (lastGroundCollider == null || lastGroundCollider.gameObject.layer != l || ownSet.Contains(lastGroundCollider)))
            {
                NoteOwnSkip(col, "on layer " + l + " like your own colliders, not part of a structure");
                return true;
            }
            return false;
        }

        // ---------------- deck probes ----------------

        static Vector3 DeckUp()
        {
            Vector3 up = Vector3.up;
            if (ship != null)
            {
                up = ship.TransformDirection(deckNormalLocal);
                if (up.sqrMagnitude < 0.01f) up = ship.up;
                if (up.sqrMagnitude < 0.01f) up = Vector3.up;
            }
            return up.normalized;
        }

        // While attached: 2 = standing on this vessel, 1 = above this vessel's deck
        // (jumping, jetpack, hole in the floor), 0 = nothing of this vessel below.
        static int ProbeDeck(Vector3 origin, out float height, out Vector3 point)
        {
            height = 0f;
            point = Vector3.zero;
            Vector3 up = DeckUp();
            float lift = originKind == 1 ? 1.0f : 0.3f;
            float reach = lift + bootHeight + Mathf.Max(LeaveHeight.Value, StickDistance.Value) + 1.5f;
            float best = float.MaxValue;
            bool any = false;
            Vector3 ta, tb;
            Tangents(up, out ta, out tb);
            // Pass 0 sphere, 1 centre ray, 2-5 rays round the feet: truss, grating and
            // thin wing or glass edges a single ray falls through.
            for (int pass = 0; pass < 6 && !any; pass++)
            {
                Vector3 from = origin + up * lift;
                if (pass == 2) from += ta * 0.3f;
                else if (pass == 3) from -= ta * 0.3f;
                else if (pass == 4) from += tb * 0.3f;
                else if (pass == 5) from -= tb * 0.3f;
                int n = pass == 0
                    ? Physics.SphereCastNonAlloc(from, 0.25f, -up, hits, reach, ~0, QueryTriggerInteraction.Ignore)
                    : Physics.RaycastNonAlloc(from, -up, hits, reach, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    RaycastHit hit = hits[i];
                    // 1.5.3: a ColliderMesh (outer hull mesh) counts too when it is this vessel's.
                    if (hit.collider == null || IsLocalCollider(hit.collider) || InOwnBody(hit)) continue;
                    if (hit.distance <= 0f && hit.point == Vector3.zero) continue; // started inside
                    if (Vector3.Dot(hit.normal, up) < 0.5f) continue;
                    float h = Vector3.Dot(origin - hit.point, up);
                    if (h < -0.6f) continue; // a ceiling or upper deck above the body
                    Transform root = HullRoot(hit.collider);
                    if (root == null || !SameVessel(root)) continue;
                    if (hit.distance >= best) continue;
                    best = hit.distance;
                    point = hit.point;
                    height = h;
                    deckHitNormal = hit.normal;
                    any = true;
                }
            }
            if (!any) return 0;
            return height <= bootHeight + Mathf.Max(StickDistance.Value, 0.3f) ? 2 : 1;
        }

        // While detached: is the body standing on some vessel right now?
        static bool ProbeGround(Vector3 origin, out Transform found, out Vector3 point, out Vector3 normal, out float height)
        {
            found = null;
            point = Vector3.zero;
            normal = Vector3.up;
            height = 0f;
            Transform body = LocalBody();
            Vector3[] dirs = new Vector3[2];
            int nd = 0;
            if (body != null) dirs[nd++] = -body.up;
            dirs[nd++] = Vector3.down;
            float best = float.MaxValue;
            for (int d = 0; d < nd; d++)
            {
                Vector3 down = dirs[d];
                if (down.sqrMagnitude < 0.01f) continue;
                down.Normalize();
                float lift = originKind == 1 ? 1.0f : 0.3f;
                Vector3 ta, tb;
                Tangents(-down, out ta, out tb);
                for (int k = 0; k < 5 && found == null; k++)
                {
                Vector3 from = origin - down * lift;
                if (k == 1) from += ta * 0.3f;
                else if (k == 2) from -= ta * 0.3f;
                else if (k == 3) from += tb * 0.3f;
                else if (k == 4) from -= tb * 0.3f;
                int n = Physics.RaycastNonAlloc(from, down, hits, lift + 2.6f, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    RaycastHit hit = hits[i];
                    if (hit.collider == null || IsMeshHull(hit.collider) || IsLocalCollider(hit.collider) || InOwnBody(hit)) continue;
                    if (Vector3.Dot(hit.normal, -down) < 0.65f) continue;
                    if (hit.distance >= best) continue;
                    Transform root = HullRoot(hit.collider);
                    if (root == null) continue;
                    best = hit.distance;
                    found = root;
                    lastGroundCollider = hit.collider;
                    point = hit.point;
                    normal = hit.normal;
                    height = Vector3.Dot(origin - hit.point, hit.normal);
                }
                }
                if (found != null) break;
            }
            lastGroundSeen = found != null && height <= 2.6f && height > -0.5f;
            return found != null && height <= 2.4f && height > -0.5f;
        }

        // Lock only after RegroundFrames frames standing at a steady height on the
        // same vessel. A jump, a fall past a hull, or a ramp you skid down never locks.
        static bool TrySampleHull()
        {
            Vector3 origin = BodyPoint();
            Transform found;
            Vector3 foundPoint;
            Vector3 foundNormal;
            float height;
            if (!ProbeGround(origin, out found, out foundPoint, out foundNormal, out height))
            {
                groundFrames = 0;
                groundShip = null;
                if (!loggedMiss)
                {
                    loggedMiss = true;
                    LogEarly().LogInfo("No hull under avatar.");
                }
                return false;
            }
            loggedMiss = false;
            if (found != groundShip || Mathf.Abs(height - groundHeight) > 0.15f)
            {
                groundShip = found;
                groundHeight = height;
                groundFrames = 1;
                return false;
            }
            groundHeight = height;
            groundFrames++;
            if (groundFrames < Mathf.Max(RegroundFrames.Value, 1)) return false;

            ship = found;
            // ProbeGround only accepts faces pointing back at the body, so the normal is
            // already "up". (Flipping it when the pivot sits a hair under the deck, as a
            // feet-level body pivot does, turned the deck upside down.)
            Vector3 nrm = foundNormal.normalized;
            deckNormalLocal = ship.InverseTransformDirection(nrm);
            if (deckNormalLocal.sqrMagnitude < 0.01f) deckNormalLocal = Vector3.up;
            bootHeight = Mathf.Clamp(Vector3.Dot(origin - foundPoint, nrm), 0f, originKind == 1 ? BodyBootMax : 2.4f);
            lastOriginKind = originKind;
            needBootMeasure = false;
            prevShipRot = ship.rotation;
            prevShipPos = ship.position;
            lastSet = origin;
            haveLast = true;
            attached = true;
            misses = 0;
            airTime = 0f;
            carryMode = 0;
            lastSupport = 2;
            groundFrames = 0;
            lastDetach = null;
            haveSafe = false;
            alertUntil = -1f;
            haveTunnelPrev = false;
            notStanding = 0f;
            Transform safeBody = Ride(Camera.main != null ? Camera.main.transform : player);
            if (safeBody != null) { safeLocal = ship.InverseTransformPoint(safeBody.position); haveSafe = true; }
            LogEarly().LogInfo("Boots locked to " + ship.name + " (deck " + bootHeight.ToString("0.00") + " m below " + (originKind == 1 ? "body" : "camera") + "; vessel " + RootHow(lastGroundCollider)
                + "; standing on " + (lastGroundCollider != null ? lastGroundCollider.name + " layer " + lastGroundCollider.gameObject.layer : "-") + ")");
            return true;
        }

        static bool IsCamera(Transform t)
        {
            if (t == null) return false;
            if (t.GetComponent<Camera>() != null) return true;
            if (Camera.main != null && t == Camera.main.transform) return true;
            return false;
        }

        static Transform savedCam;
        static Vector3 savedCamPos;
        static Quaternion savedCamRot;
        static bool camSaved;

        static void RememberCamera()
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            if (camSaved && savedCam == cam.transform) return;
            savedCam = cam.transform;
            savedCamPos = savedCam.localPosition;
            savedCamRot = savedCam.localRotation;
            camSaved = true;
        }

        static void RestoreCamera()
        {
            if (!camSaved || savedCam == null) return;
            if (savedCam.parent == null) return;
            savedCam.localPosition = savedCamPos;
            savedCam.localRotation = savedCamRot;
            LogEarly().LogInfo("Camera put back on the body.");
        }

        // Which vessel a collider belongs to. Empyrion builds each structure from
        // 16-block chunks; every chunk holds one collider per mesh group (blocksCollider,
        // modelsCollider for windows, glass and model blocks, cutoutCollider for truss and
        // similar). The structure itself carries an MBS_E component (the game's own
        // collider -> entity lookup, XRefE, walks up to it), so that is the vessel. The
        // Rigidbody, when there is one, sits on that same object, which can be a
        // scene root. Results are cached per collider.
        static readonly Dictionary<Collider, Transform> rootCache = new Dictionary<Collider, Transform>();

        static Transform HullRoot(Collider col)
        {
            if (col == null || col is CharacterController) return null;
            Transform cached;
            if (rootCache.TryGetValue(col, out cached))
            {
                if (cached != null && col.transform.IsChildOf(cached)) return cached;
                rootCache.Remove(col);
            }
            Transform root = FindHullRoot(col);
            if (root != null)
            {
                if (rootCache.Count > 4096) rootCache.Clear();
                rootCache[col] = root;
            }
            return root;
        }

        static Transform FindHullRoot(Collider col)
        {
            string typeName = col.GetType().Name;
            if (typeName.IndexOf("Terrain", StringComparison.OrdinalIgnoreCase) >= 0) return null;
            Transform t = col.transform;
            while (t != null)
            {
                if (t.name.IndexOf("terrain", StringComparison.OrdinalIgnoreCase) >= 0) return null;
                if (t == t.root) break;
                t = t.parent;
            }
            if (player != null && (col.transform == player || col.transform.IsChildOf(player))) return null;
            // 1.5.3: the game's own collider -> structure link. XRefE sits on the collider
            // or its parent and can point at the MBS_E root from a separate physics
            // hierarchy ("Physics", "GameObject"), which is why 1.5.2 locked to those.
            Transform viaRef = XRefTarget(col.transform);
            if (viaRef == null && col.transform.parent != null) viaRef = XRefTarget(col.transform.parent);
            if (viaRef != null) return viaRef;
            Transform entity = null;
            Transform rigid = null;
            for (t = col.transform; t != null; t = t.parent)
            {
                if (player != null && t == player) return null;
                if (entity == null && IsEntity(t)) entity = t;
                if (t.GetComponent<Rigidbody>() != null) rigid = t;
                if (t == t.root) break;
            }
            Transform found = entity != null ? entity : rigid;
            if (found == null)
            {
                // Chunk collider without either: the chunk's parent holds all chunks.
                Transform chunk = col.transform.parent;
                if (col.name.EndsWith("Collider", StringComparison.Ordinal) && chunk != null && chunk.parent != null)
                    found = chunk.parent;
                else
                    found = col.transform;
            }
            if (found.GetComponent<CharacterController>() != null) return null;
            Type anim = AnimatorType();
            if (anim != null && found.GetComponent(anim) != null) return null;
            return found;
        }

        static bool IsEntity(Transform t)
        {
            Component[] cs = t.GetComponents<Component>();
            for (int i = 0; i < cs.Length; i++)
            {
                if (cs[i] != null && cs[i].GetType().Name == "MBS_E") return true;
            }
            return false;
        }

        static bool IsMeshHull(Collider col)
        {
            return col.name.IndexOf("ColliderMesh", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static Transform Ride(Transform view)
        {
            if (view == null) return null;
            Transform anchored = Anchor();
            if (anchored != null) return IsShipPiece(anchored) ? null : anchored;
            Transform body = view;
            while (body.parent != null && body.parent != body.root)
            {
                if (IsShipPiece(body.parent)) break;
                body = body.parent;
            }
            if (body == view || IsShipPiece(body)) return null;
            if (body.GetComponent<Camera>() != null) return null;
            if (Vector3.Distance(body.position, view.position) > 6f) return null;
            return body;
        }

        static bool OnShip(Transform view)
        {
            Transform t = view;
            while (t != null)
            {
                if (t == ship) return true;
                if (t == t.root) break;
                t = t.parent;
            }
            return false;
        }

        // Where the ship's last step takes a point that rode along with it.
        static Vector3 BodyShift(Vector3 point, Quaternion shipDelta)
        {
            if (ship == null) return Vector3.zero;
            return ship.position + shipDelta * (point - prevShipPos) - point;
        }

        static Vector3 ShipShift(Vector3 from, Quaternion shipDelta)
        {
            if (!haveView || ship == null) return Vector3.zero;
            Vector3 carried = ship.position + shipDelta * (lastView - prevShipPos);
            return carried - lastView;
        }

        static void Carry(Transform body, Vector3 shipMotion)
        {
            if (!haveLast || ship == null || body == ship) return;
            if (ship.IsChildOf(body)) return;
            if (body.GetComponent<Camera>() != null) return;
            if (shipMotion.sqrMagnitude <= 0f) return;
            body.position += shipMotion;
            lastSet = body.position;
        }

        static bool SameVessel(Transform root)
        {
            if (root == null || ship == null) return false;
            if (root == ship || root.IsChildOf(ship) || ship.IsChildOf(root)) return true;
            return root.parent != null && root.parent == ship.parent && root.parent != root.root;
        }

        // Push the body back up when it has sunk into the deck. Only runs on a
        // frame where the probe says you are standing on this vessel.
        // 1.5.7: the game's player body (RbCtrlCharacter) has its pivot at the feet, so it
        // stands 0.00 m above the deck (every log). 1.5.6 let the boot height be up to 0.3 m:
        // locking while the body was still tilted against a sideways face (before ship
        // gravity turned it) measured 0.17 m (the capsule's round bottom), and the deck hold
        // then lifted the body back to 0.17 m every time it settled: 20 lifts every 2 s,
        // the screen jumping, and the body sliding while it was off the face. On the body
        // the boot height is now at most 0.05 m, so the hold only lifts a body that really
        // sank into the floor (0.15 m and more).
        const float BodyBootMax = 0.05f;

        static void HoldDeck(Transform body, float above)
        {
            if (ship == null) return;
            // 1.5.5: only for the player body (feet), never measured from the camera (its
            // height changes with crouch, bob, smoothing and 3rd person), and not right
            // after a hold-down.
            if (originKind != 1) { sinkFrames = 0; return; }
            if (above >= bootHeight - 0.15f || above < bootHeight - 1.5f) { sinkFrames = 0; return; }
            if (!VerticalOk(1)) return;
            sinkFrames = 0;
            lastLiftTime = Time.unscaledTime;
            liftsUp++;
            Vector3 up = DeckUp();
            SafeShift(body, up * Mathf.Min(bootHeight - above, 0.35f), "lift out of the floor");
        }

        static bool IsShipPiece(Transform t)
        {
            if (t == null || ship == null) return false;
            if (t == ship) return true;
            if (ship.IsChildOf(t) || t.IsChildOf(ship)) return true;
            return false;
        }

        // ---------------- ship gravity (1.5.2-proto, Experimental.ShipGravity) ----------------
        // Empyrion's local player (RbCtrlCharacter) is a Rigidbody that applies its own
        // gravity every physics step from three fields on the player entity: the gravity
        // vector, its strength and its unit direction. A gravity service rewrites them
        // every few steps (planet gravity, or a ship's gravity generators in space). The
        // game also turns the body so its up faces away from that direction, jumps
        // against it and checks the ground along it.
        // While the boots are locked we point that direction at the deck (-DeckUp) and
        // keep the game's own strength, so the game's controller pulls you onto the
        // deck; the body is turned with the deck (the same tilt the deck made this
        // frame, plus a capped correction). No ship control, no extra raycasts.
        // The game's names are obfuscated, so the fields and the update method are found
        // by shape once per body (IL of RbCtrlCharacter's own calls), never by name.
        const float GravityTurnRate = 540f;   // deg/s correction toward the deck's up
        const float GravityMinStrength = 0.3f; // below this the game says zero-g: leave it alone
        static object gravEntity;
        static Transform gravBody;
        static int gravBindFrame = -100000;
        static bool gravBound, gravActive, gravVerified, gravPatched;
        static string gravFailLogged;
        static MethodBase gravMethod;
        static Func<object, Vector3> gravGetDir, gravGetVec;
        static Func<object, float> gravGetMag;
        static Action<object, Vector3> gravSetDir, gravSetVec;
        static Action<object, float> gravSetMag;
        static Vector3 gravDown = Vector3.down;
        static Vector3 gravLastDir;
        static Vector3 worldGrav;
        static bool haveWorldGrav;
        static float uprightUntil = -1f;
        static int gravWrites, gravPostfixes, gravGameRewrites;
        static System.Reflection.Emit.OpCode[] ilOne, ilTwo;

        static void GravityFail(string why)
        {
            if (gravFailLogged == why) return;
            gravFailLogged = why;
            LogEarly().LogWarning("Ship gravity: " + why + " (not active; retried every 60 frames while the boots are locked).");
        }

        // Per frame, after the deck probe. Cost when the option is off: one bool.
        static void ShipGravityTick(Transform view)
        {
            if (ShipGravity == null || !ShipGravity.Value)
            {
                if (gravActive) GravityRelease("option off");
                return;
            }
            bool want = attached && ship != null && view != null && !OnShip(view);
            if (want && GravityBind(view))
            {
                object e = gravEntity;
                if (gravActive && (gravGetDir(e) - gravLastDir).sqrMagnitude > 1e-6f)
                {
                    // The game recomputed gravity without our postfix (patch missing).
                    worldGrav = gravGetVec(e);
                    haveWorldGrav = true;
                    gravGameRewrites++;
                    gravOtherRefreshes++;
                    if (gravMode == 1 && !gravOtherLogged)
                    {
                        gravOtherLogged = true;
                        LogEarly().LogInfo("Ship gravity: the game also refreshes your gravity outside its counter (its world update for every entity, once per game tick); ship gravity is written again every frame and in every physics step.");
                    }
                }
                GravityHold(e);
                float m = gravGetMag(e);
                if (m >= GravityMinStrength)
                {
                    if (!gravActive)
                    {
                        if (!GravityVerify(e)) return;
                        worldGrav = gravGetVec(e);
                        haveWorldGrav = true;
                        gravActive = true;
                        uprightUntil = -1f;
                        LogEarly().LogInfo("Ship gravity on: " + m.ToString("0.00") + " m/s\u00b2 toward the deck of " + ship.name + (gravMode == 1 ? " (game refresh held)" : gravPatched ? " (patched)" : " (no patch: per-frame only)"));
                    }
                    Vector3 up = DeckUp();
                    if (prevShipRot != ship.rotation)
                    {
                        // Turn the body by the tilt the deck made since last frame.
                        Vector3 prevUp = (prevShipRot * deckNormalLocal).normalized;
                        Quaternion tilt = Swing(prevUp, up);
                        gravBody.rotation = tilt * gravBody.rotation;
                    }
                    TurnBody(gravBody, up, GravityTurnRate);
                    gravDown = -up;
                    gravSetDir(e, gravDown);
                    gravSetVec(e, gravDown * m);
                    gravLastDir = gravDown;
                    gravWrites++;
                    EnsureStepper();
                    return;
                }
            }
            if (gravActive) GravityRelease(want ? "no gravity here" : "boots not on a deck");
        }

        // Postfix on the game's gravity update (and the sim's stand-in for it).
        static void GravityOverride(object e)
        {
            if (!gravActive || e == null || !ReferenceEquals(e, gravEntity)) return;
            worldGrav = gravGetVec(e);
            haveWorldGrav = true;
            float m = gravGetMag(e);
            gravPostfixes++;
            if (m < GravityMinStrength) return;
            gravSetDir(e, gravDown);
            gravSetVec(e, gravDown * m);
            gravLastDir = gravDown;
        }

        // Give the game its own gravity back. Runs on every Detach (toggle, edge, warp...).
        static void GravityRelease(string why)
        {
            if (!gravActive) return;
            gravActive = false;
            if (gravMode == 1 && gravCtrl != null && gravSetCount != null) gravSetCount(gravCtrl, 0); // the game refreshes on its next step
            if (gravEntity != null && haveWorldGrav)
            {
                float m = worldGrav.magnitude;
                gravSetVec(gravEntity, worldGrav);
                gravSetMag(gravEntity, m);
                gravSetDir(gravEntity, m > 0.0001f ? worldGrav / m : Vector3.zero);
            }
            uprightUntil = Time.unscaledTime + 3f;
            LogEarly().LogInfo("Ship gravity off (" + why + "), game gravity back: " + worldGrav);
        }

        // After a release: turn the body back upright to the game's gravity (the game
        // does this too; this only makes sure). Runs even while the lock is off.
        static void GravityUpright()
        {
            if (uprightUntil < 0f) return;
            if (gravActive || gravBody == null || !haveWorldGrav || Time.unscaledTime > uprightUntil) { uprightUntil = -1f; return; }
            float m = worldGrav.magnitude;
            if (m < GravityMinStrength) { uprightUntil = -1f; return; }
            if (TurnBody(gravBody, -worldGrav / m, GravityTurnRate)) uprightUntil = -1f;
        }

        static bool TurnBody(Transform body, Vector3 up, float rate)
        {
            if (body == null) return true;
            Vector3 cur = body.up;
            float dot = Vector3.Dot(cur, up);
            if (dot > 0.99996f) return true;
            float ang = Mathf.Acos(Mathf.Clamp(dot, -1f, 1f)) * Mathf.Rad2Deg;
            Vector3 axis = Vector3.Cross(cur, up);
            if (axis.sqrMagnitude < 1e-8f) axis = body.forward; // straight opposite: roll over
            float step = Mathf.Min(ang, rate * Mathf.Max(Time.unscaledDeltaTime, 0f));
            // 1.5.5: a big turn pivots about the body's centre, not its feet (a turn about the
            // feet swings your head 1.8 m through whatever is there)
            Vector3 centre = body.position + cur * 0.9f;
            body.rotation = Quaternion.AngleAxis(step, axis) * body.rotation;
            if (ang > 60f && gravActive && attached) body.position = centre - body.up * 0.9f;
            return step >= ang - 0.01f;
        }

        static Quaternion Swing(Vector3 from, Vector3 to)
        {
            float d = Vector3.Dot(from, to);
            if (d > 0.9999999f) return Quaternion.identity;
            Vector3 axis = Vector3.Cross(from, to);
            if (axis.sqrMagnitude < 1e-12f)
            {
                // 1.5.5: straight opposite (a 180 deg flip): any axis across "from" will do.
                // 1.5.4 returned "no turn" here, so a grab onto an underside never flipped you.
                axis = Vector3.Cross(from, Mathf.Abs(from.x) < 0.9f ? Vector3.right : Vector3.forward);
            }
            return Quaternion.AngleAxis(Mathf.Acos(Mathf.Clamp(d, -1f, 1f)) * Mathf.Rad2Deg, axis);
        }

        // Sanity check the field roles the first time gravity is non-zero.
        static bool GravityVerify(object e)
        {
            if (gravVerified) return true;
            Vector3 d = gravGetDir(e);
            Vector3 v = gravGetVec(e);
            float m = gravGetMag(e);
            bool ok = Mathf.Abs(d.magnitude - 1f) < 0.02f && Mathf.Abs(v.magnitude - m) < 0.02f * Mathf.Max(m, 1f)
                && Vector3.Dot(d, v) > 0.98f * m;
            if (!ok)
            {
                gravBound = false;
                gravEntity = null;
                GravityFail("field check failed (dir " + d + ", vec " + v + ", strength " + m + ")");
                return false;
            }
            gravVerified = true;
            return true;
        }

        // Find the player's gravity fields and the game's update method, once per body.
        static int gravBindTries;
        static bool GravityBind(Transform view)
        {
            Transform a = Anchor();
            if (gravBound && gravEntity != null && gravBody != null && gravBody == a) return true;
            if (gravBindFrame >= 0 && Time.frameCount - gravBindFrame < 60) return false;
            gravBindFrame = Time.frameCount;
            gravBindTries++;
            gravBound = false;
            gravEntity = null;
            gravVerified = false;
            try
            {
                Component ctrl = anchorCtrl;
                if (a == null || ctrl == null) { GravityFail("no RbCtrlCharacter found (camera hierarchy and scene search); retrying every second while locked"); return false; }
                if (ilOne == null) BuildIlTable();
                Type ct = ctrl.GetType();
                FieldInfo[] fields = ct.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < fields.Length; i++)
                {
                    Type ft = fields[i].FieldType;
                    if (ft.IsValueType || ft == typeof(string) || typeof(UnityEngine.Object).IsAssignableFrom(ft)) continue;
                    object val = fields[i].GetValue(ctrl);
                    if (val == null) continue;
                    FieldInfo dir, vec, mag;
                    MethodBase caller;
                    int callAt;
                    MethodBase update = FindGravityUpdate(ct, val.GetType(), out dir, out vec, out mag, out caller, out callAt);
                    if (update == null) continue;
                    gravGetDir = FieldGetter<Vector3>(dir); gravGetVec = FieldGetter<Vector3>(vec); gravGetMag = FieldGetter<float>(mag);
                    gravSetDir = FieldSetter<Vector3>(dir); gravSetVec = FieldSetter<Vector3>(vec); gravSetMag = FieldSetter<float>(mag);
                    Vector3 d0 = gravGetDir(val);
                    if (d0.sqrMagnitude > 0.0001f && Mathf.Abs(d0.magnitude - 1f) > 0.02f) continue;
                    gravEntity = val;
                    gravBody = a;
                    gravBound = true;
                    gravFailLogged = null;
                    gravMethod = update;
                    gravCtrl = ctrl;
                    // 1.5.4: hold the game's refresh counter instead of patching (Harmony's
                    // rebuild of the obfuscated method fails on this build: IL Compile Error).
                    string holdWhy = FindRefreshHold(ct, caller, callAt, update);
                    if (holdWhy == null) gravMode = 1;
                    else
                    {
                        if (gravPatchTriedFor != update) { gravPatched = PatchGravity(update); gravPatchTriedFor = update; }
                        gravMode = gravPatched ? 2 : 3;
                    }
                    string modeText = gravMode == 1
                        ? "game refresh held via " + ct.Name + "." + gravCounter.Name + " (int counter before/after the call in " + gravHoldSite + "), own refresh every 30 frames through " + gravServiceGetter.DeclaringType.Name + "." + gravServiceGetter.Name + "(); no Harmony patch"
                        : gravMode == 2 ? "patched (refresh counter not found: " + holdWhy + ")" : "NOT patched, per-frame writes only (refresh counter not found: " + holdWhy + ")";
                    LogEarly().LogInfo("Ship gravity: bound " + ct.Name + "." + fields[i].Name + " (" + val.GetType().Name + ") on " + PathOf(a) + " (found by " + anchorHow + ", try " + gravBindTries + "), update " + update.DeclaringType.Name + "." + update.Name
                        + ", fields dir/vec/strength = " + dir.Name + "/" + vec.Name + "/" + mag.Name + ", " + modeText);
                    return true;
                }
                GravityFail("no gravity update found on " + ct.Name + " at " + PathOf(a));
            }
            catch (Exception ex) { GravityFail("bind failed: " + ex.Message); }
            return false;
        }

        // A method RbCtrlCharacter calls with the entity as its only argument that stores
        // exactly two Vector3 fields and a float of that entity, last the direction:
        // gravity = vector, strength = |vector|, direction = vector.normalized.
        static MethodBase FindGravityUpdate(Type ctrlType, Type entityType, out FieldInfo dir, out FieldInfo vec, out FieldInfo mag, out MethodBase caller, out int callAt)
        {
            dir = vec = mag = null;
            caller = null;
            callAt = -1;
            MethodInfo[] ms = ctrlType.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            List<MethodBase> seen = new List<MethodBase>();
            for (int i = 0; i < ms.Length; i++)
            {
                List<KeyValuePair<int, int>> ops = ReadIl(ms[i]);
                for (int k = 0; k < ops.Count; k++)
                {
                    if (ops[k].Key != System.Reflection.Emit.OpCodes.Call.Value && ops[k].Key != System.Reflection.Emit.OpCodes.Callvirt.Value) continue;
                    MethodBase callee = null;
                    try { callee = ms[i].Module.ResolveMethod(ops[k].Value); } catch { }
                    if (callee == null || seen.Contains(callee)) continue;
                    seen.Add(callee);
                    ParameterInfo[] ps = callee.GetParameters();
                    if (callee.IsStatic || ps.Length != 1 || ps[0].ParameterType == typeof(object) || !ps[0].ParameterType.IsAssignableFrom(entityType)) continue;
                    MethodInfo mi = callee as MethodInfo;
                    if (mi == null || mi.ReturnType != typeof(void)) continue;
                    // stores into the entity, in IL order
                    List<KeyValuePair<int, int>> cops = ReadIl(callee);
                    List<FieldInfo> vecs = new List<FieldInfo>();
                    FieldInfo lastVec = null, lastFloat = null;
                    int floats = 0;
                    for (int j = 0; j < cops.Count; j++)
                    {
                        if (cops[j].Key != System.Reflection.Emit.OpCodes.Stfld.Value) continue;
                        FieldInfo f = null;
                        try { f = callee.Module.ResolveField(cops[j].Value); } catch { }
                        if (f == null || f.IsStatic || !f.DeclaringType.IsAssignableFrom(entityType)) continue;
                        if (f.FieldType == typeof(Vector3)) { if (!vecs.Contains(f)) vecs.Add(f); lastVec = f; }
                        else if (f.FieldType == typeof(float)) { if (f != lastFloat) floats++; lastFloat = f; }
                    }
                    if (vecs.Count != 2 || lastFloat == null) continue;
                    dir = lastVec;
                    vec = vecs[0] == lastVec ? vecs[1] : vecs[0];
                    mag = lastFloat;
                    caller = ms[i];
                    callAt = k;
                    return callee;
                }
            }
            return null;
        }

        static void BuildIlTable()
        {
            ilOne = new System.Reflection.Emit.OpCode[256];
            ilTwo = new System.Reflection.Emit.OpCode[256];
            FieldInfo[] fs = typeof(System.Reflection.Emit.OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(System.Reflection.Emit.OpCode)) continue;
                System.Reflection.Emit.OpCode o = (System.Reflection.Emit.OpCode)fs[i].GetValue(null);
                ushort v = (ushort)o.Value;
                if (v < 0x100) ilOne[v] = o;
                else if ((v & 0xff00) == 0xfe00) ilTwo[v & 0xff] = o;
            }
        }

        // (opcode value, 4-byte operand) for every call/callvirt/stfld in a method body.
        static List<KeyValuePair<int, int>> ReadIl(MethodBase m)
        {
            List<KeyValuePair<int, int>> list = new List<KeyValuePair<int, int>>();
            byte[] il = null;
            try { MethodBody b = m.GetMethodBody(); if (b != null) il = b.GetILAsByteArray(); } catch { }
            if (il == null) return list;
            int p = 0;
            while (p < il.Length)
            {
                System.Reflection.Emit.OpCode op;
                if (il[p] == 0xFE) { if (p + 1 >= il.Length) break; op = ilTwo[il[p + 1]]; p += 2; }
                else { op = ilOne[il[p]]; p += 1; }
                int size;
                switch (op.OperandType)
                {
                    case System.Reflection.Emit.OperandType.InlineNone: size = 0; break;
                    case System.Reflection.Emit.OperandType.ShortInlineBrTarget:
                    case System.Reflection.Emit.OperandType.ShortInlineI:
                    case System.Reflection.Emit.OperandType.ShortInlineVar: size = 1; break;
                    case System.Reflection.Emit.OperandType.InlineVar: size = 2; break;
                    case System.Reflection.Emit.OperandType.InlineI8:
                    case System.Reflection.Emit.OperandType.InlineR: size = 8; break;
                    case System.Reflection.Emit.OperandType.InlineSwitch:
                        size = p + 4 <= il.Length ? 4 + 4 * BitConverter.ToInt32(il, p) : 4; break;
                    default: size = 4; break;
                }
                if (size == 4 && p + 4 <= il.Length && (op.Value == System.Reflection.Emit.OpCodes.Call.Value || op.Value == System.Reflection.Emit.OpCodes.Callvirt.Value || op.Value == System.Reflection.Emit.OpCodes.Stfld.Value))
                    list.Add(new KeyValuePair<int, int>(op.Value, BitConverter.ToInt32(il, p)));
                p += size;
            }
            return list;
        }

        // Allocation-free field access (no boxing per frame), built once.
        static Func<object, T> FieldGetter<T>(FieldInfo f)
        {
            var dm = new System.Reflection.Emit.DynamicMethod("hw_get_" + f.Name, typeof(T), new[] { typeof(object) }, f.DeclaringType, true);
            var il = dm.GetILGenerator();
            il.Emit(System.Reflection.Emit.OpCodes.Ldarg_0);
            il.Emit(System.Reflection.Emit.OpCodes.Castclass, f.DeclaringType);
            il.Emit(System.Reflection.Emit.OpCodes.Ldfld, f);
            il.Emit(System.Reflection.Emit.OpCodes.Ret);
            return (Func<object, T>)dm.CreateDelegate(typeof(Func<object, T>));
        }

        static Action<object, T> FieldSetter<T>(FieldInfo f)
        {
            var dm = new System.Reflection.Emit.DynamicMethod("hw_set_" + f.Name, null, new[] { typeof(object), typeof(T) }, f.DeclaringType, true);
            var il = dm.GetILGenerator();
            il.Emit(System.Reflection.Emit.OpCodes.Ldarg_0);
            il.Emit(System.Reflection.Emit.OpCodes.Castclass, f.DeclaringType);
            il.Emit(System.Reflection.Emit.OpCodes.Ldarg_1);
            il.Emit(System.Reflection.Emit.OpCodes.Stfld, f);
            il.Emit(System.Reflection.Emit.OpCodes.Ret);
            return (Action<object, T>)dm.CreateDelegate(typeof(Action<object, T>));
        }

        // ---------------- local player anchor (1.5.3) ----------------
        // The game's local player is the object with RbCtrlCharacter (Rigidbody, own
        // gravity). The camera is not always under it (a separate camera/arms rig), and
        // 1.5.2 then carried the camera rig instead of you, flipped between body guesses,
        // and could not hold you at the edge. Found on the camera's parents, else by a
        // scene search for the enabled controller nearest the camera; kept while valid.
        static Type rbCtrlType;
        static bool rbCtrlLooked;
        static Component anchorCtrl;
        static Transform anchor;
        static Camera anchorCam;
        static int anchorFrame = -1000;
        static string anchorHow = "-";
        static Transform lastBodySource;
        static Transform lastTrack;
        static Collider lastGroundCollider;
        static int bodySourceChanges;

        static Type RbCtrlType()
        {
            if (rbCtrlLooked) return rbCtrlType;
            rbCtrlLooked = true;
            Assembly[] all = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < all.Length && rbCtrlType == null; i++)
            {
                try { rbCtrlType = all[i].GetType("RbCtrlCharacter", false); } catch { }
            }
            return rbCtrlType;
        }

        static bool CtrlEnabled(Component c)
        {
            if (c == null || !c.gameObject.activeInHierarchy) return false;
            Behaviour b = c as Behaviour;
            return b == null || b.enabled;
        }

        const float AnchorKeep = 60f, AnchorFar = 30f;   // 1.5.6: 3rd-person zoom

        static Transform Anchor()
        {
            Camera cam = Camera.main;
            if (cam == null) return null;
            int age = Time.frameCount - anchorFrame;
            if (anchorCam == cam && age >= 0 && age < 30)
                return anchor;
            Vector3 eye = cam.transform.position;
            // 1.5.6: keep the body once found, however far the camera is. In 3rd person (V) the
            // mouse wheel zooms the camera out well past 8 m; 1.5.5 then lost the body, measured
            // from the camera and let go of the hull. Only a new camera, a disabled controller
            // or a body more than AnchorKeep m away (a respawn far off) searches again.
            if (anchorCam == cam && anchor != null && CtrlEnabled(anchorCtrl) && Vector3.Distance(anchor.position, eye) < AnchorKeep)
            {
                anchorFrame = Time.frameCount;
                return anchor;
            }
            anchorCam = cam;
            anchorFrame = Time.frameCount;
            Type ty = RbCtrlType();
            Component found = null;
            string how = "-";
            if (ty != null)
            {
                Transform t = cam.transform;
                for (int depth = 0; t != null && depth < 12 && found == null; depth++, t = t.parent)
                {
                    Component c = t.GetComponent(ty);
                    if (c != null && CtrlEnabled(c)) { found = c; how = "camera hierarchy"; }
                }
                if (found == null)
                {
                    UnityEngine.Object[] all = UnityEngine.Object.FindObjectsOfType(ty);
                    float best = 8f;
                    int n = 0;
                    for (int i = 0; i < all.Length; i++)
                    {
                        Component c = all[i] as Component;
                        if (!CtrlEnabled(c)) continue;
                        n++;
                        float d = Vector3.Distance(c.transform.position, eye);
                        if (d < best) { best = d; found = c; }
                    }
                    // 1.5.6: the camera may already be zoomed out (3rd person) when the search
                    // runs: take the nearest controller within AnchorFar m, the previous body first.
                    if (found == null)
                    {
                        best = AnchorFar;
                        for (int i = 0; i < all.Length; i++)
                        {
                            Component c = all[i] as Component;
                            if (!CtrlEnabled(c)) continue;
                            float d = Vector3.Distance(c.transform.position, eye);
                            if (c == anchorCtrl && d < AnchorFar) { best = -1f; found = c; break; }
                            if (d < best) { best = d; found = c; }
                        }
                    }
                    if (found != null) how = best < 0f ? "scene search (" + n + " enabled controller(s), same body as before, camera " + Vector3.Distance(found.transform.position, eye).ToString("0.0") + " m away)" : "scene search (" + n + " enabled controller(s), nearest " + best.ToString("0.0") + " m from the camera)";
                }
            }
            Transform next = found != null ? found.transform : null;
            if (next != anchor || anchorHow == "-")
            {
                if (next == null) LogEarly().LogInfo("Local player: no RbCtrlCharacter " + (ty == null ? "type in this game" : "near the camera") + "; using the camera/body heuristics.");
                else LogEarly().LogInfo("Local player: " + PathOf(next) + " via " + how + "; camera " + (cam.transform.IsChildOf(next) ? "under" : "NOT under") + " the body (" + PathOf(cam.transform) + ").");
            }
            anchor = next;
            anchorCtrl = found;
            anchorHow = next != null ? how : "none";
            return anchor;
        }

        // Where your motion is measured: the body when known, else the camera.
        static Transform TrackPoint(Transform view)
        {
            Transform a = Anchor();
            Transform t = a != null ? a : view;
            if (t != lastTrack)
            {
                LogEarly().LogInfo("Motion reference: " + (lastTrack != null ? lastTrack.name : "-") + " -> " + (t != null ? t.name : "-") + (a != null ? " (player body)" : " (camera, no body found)") + "; view history reset (no teleport check this frame).");
                lastTrack = t;
                haveView = false;
            }
            return t;
        }

        static bool Seated(Transform view)
        {
            if (OnShip(view)) return true;
            Transform a = Anchor();
            return a != null && OnShip(a);
        }

        // The body guess changed (camera hierarchy / tight fallback / RbCtrlCharacter):
        // the reference point moves, so re-measure the boot height and skip one
        // teleport comparison instead of reading the jump as a teleport.
        static void NoteBodySource(Transform next, string how)
        {
            if (next == lastBodySource) return;
            if (lastBodySource != null || next != null)
            {
                bodySourceChanges++;
                LogEarly().LogInfo("Body source: " + (lastBodySource != null ? lastBodySource.name : "none") + " -> " + (next != null ? next.name + " (" + how + ")" : "none") + "; boot height re-measured, view history reset.");
            }
            lastBodySource = next;
            haveView = false;
            needBootMeasure = true;
        }

        static string PathOf(Transform t)
        {
            if (t == null) return "-";
            string p = t.name;
            int depth = 0;
            for (Transform u = t.parent; u != null && depth < 8; u = u.parent, depth++) p = u.name + "/" + p;
            return p;
        }

        // XRefE / XRefBase (game type, by name): its Transform fields point at the
        // structure; the MBS_E on that transform or above it is the vessel.
        static readonly Dictionary<Type, FieldInfo[]> xrefFields = new Dictionary<Type, FieldInfo[]>();
        static Transform XRefTarget(Transform t)
        {
            if (t == null) return null;
            Component[] cs = t.GetComponents<Component>();
            for (int i = 0; i < cs.Length; i++)
            {
                Component c = cs[i];
                if (c == null || !IsXRef(c.GetType())) continue;
                FieldInfo[] fs;
                if (!xrefFields.TryGetValue(c.GetType(), out fs))
                {
                    List<FieldInfo> l = new List<FieldInfo>();
                    for (Type ty = c.GetType(); ty != null && ty != typeof(Component); ty = ty.BaseType)
                    {
                        FieldInfo[] all = ty.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                        for (int k = 0; k < all.Length; k++) if (all[k].FieldType == typeof(Transform)) l.Add(all[k]);
                    }
                    fs = l.ToArray();
                    xrefFields[c.GetType()] = fs;
                }
                for (int k = 0; k < fs.Length; k++)
                {
                    Transform target = fs[k].GetValue(c) as Transform;
                    Transform e = EntityAtOrAbove(target);
                    if (e != null) return e;
                }
                Transform up = EntityAtOrAbove(c.transform);
                if (up != null) return up;
            }
            return null;
        }

        static bool IsXRef(Type t)
        {
            for (; t != null; t = t.BaseType)
                if (t.Name == "XRefE" || t.Name == "XRefBase") return true;
            return false;
        }

        static Transform EntityAtOrAbove(Transform t)
        {
            for (int depth = 0; t != null && depth < 16; depth++, t = t.parent)
            {
                if (IsEntity(t)) return t;
                if (t == t.root) break;
            }
            return null;
        }

        // For the log: how a collider was tied to its vessel.
        static string RootHow(Collider col)
        {
            if (col == null) return "-";
            try
            {
                if (XRefTarget(col.transform) != null || (col.transform.parent != null && XRefTarget(col.transform.parent) != null)) return "MBS_E via XRefE";
                if (EntityAtOrAbove(col.transform) != null) return "MBS_E ancestor";
                for (Transform t = col.transform; t != null; t = t.parent)
                {
                    if (t.GetComponent<Rigidbody>() != null) return "Rigidbody '" + t.name + "' (no MBS_E found)";
                    if (t == t.root) break;
                }
                return "generic fallback (no MBS_E, XRefE or Rigidbody)";
            }
            catch (Exception ex) { return "resolve failed: " + ex.Message; }
        }

        // ---------------- game gravity refresh hold (1.5.4) ----------------
        // RbCtrlCharacter.FixedUpdate counts a private int down and, when it runs out,
        // calls the gravity service (which writes world / generator gravity into the
        // entity) and resets the counter; the same FixedUpdate then applies that
        // gravity. Harmony cannot patch the service on this game build (Mono "IL Compile
        // Error": the obfuscator gives several fields the same name, so a rebuilt copy
        // of the method resolves the wrong field). Instead, while the boots are locked
        // the counter is kept above zero, so the game never overwrites our gravity, and
        // Hullwalker calls the same service itself every 30 frames to read the game's
        // current strength. No patch, no rewritten game code. Found by shape: the int
        // field stored right before and right after the call to the gravity update.
        static FieldInfo gravCounter;
        static Func<object, int> gravGetCount;
        static Action<object, int> gravSetCount;
        static MethodInfo gravServiceGetter;
        static Component gravCtrl;
        static int gravMode;            // 0 unbound, 1 refresh held, 2 Harmony postfix, 3 per frame only
        static int gravRefreshFrame = -100000;
        static int gravRefreshes;
        static bool gravHoldBrokenLogged;
        static readonly object[] gravArgs = new object[1];
        static MethodBase gravPatchTriedFor;

        // Every call site of the update in the controller's own methods is tried (the game
        // also calls it once from Start, without a counter; the FixedUpdate one has it).
        static string FindRefreshHold(Type ct, MethodBase caller, int callAt, MethodBase update)
        {
            gravCounter = null; gravServiceGetter = null; gravGetCount = null; gravSetCount = null;
            string why = "no call site";
            MethodInfo[] ms = ct.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++)
            {
                List<KeyValuePair<int, int>> ops = ReadIl(ms[i]);
                for (int k = 1; k < ops.Count; k++)
                {
                    if (ops[k].Key != System.Reflection.Emit.OpCodes.Call.Value && ops[k].Key != System.Reflection.Emit.OpCodes.Callvirt.Value) continue;
                    MethodBase callee = null;
                    try { callee = ms[i].Module.ResolveMethod(ops[k].Value); } catch { }
                    if (callee != update) continue;
                    string w = HoldAt(ct, ms[i], ops, k, update);
                    if (w == null) { gravHoldSite = ct.Name + "." + ms[i].Name; return null; }
                    why = ms[i].Name + ": " + w;
                }
            }
            return why;
        }

        static string gravHoldSite = "-";
        static string HoldAt(Type ct, MethodBase caller, List<KeyValuePair<int, int>> ops, int callAt, MethodBase update)
        {
            // the service instance: the static getter called right before the update
            MethodInfo getter = null;
            try { getter = caller.Module.ResolveMethod(ops[callAt - 1].Value) as MethodInfo; } catch { }
            if (getter == null || !getter.IsStatic || getter.GetParameters().Length != 0 || !update.DeclaringType.IsAssignableFrom(getter.ReturnType))
                return "no static service getter before the call";
            FieldInfo after = null;
            for (int j = callAt + 1; j < ops.Count && j <= callAt + 2; j++)
            {
                if (ops[j].Key != System.Reflection.Emit.OpCodes.Stfld.Value) continue;
                FieldInfo f = null;
                try { f = caller.Module.ResolveField(ops[j].Value); } catch { }
                if (f != null && !f.IsStatic && f.FieldType == typeof(int) && f.DeclaringType.IsAssignableFrom(ct)) { after = f; break; }
            }
            if (after == null) return "no int counter reset after the call";
            bool before = false;
            for (int j = callAt - 2; j >= 0 && j >= callAt - 6; j--)
            {
                if (ops[j].Key != System.Reflection.Emit.OpCodes.Stfld.Value) continue;
                FieldInfo f = null;
                try { f = caller.Module.ResolveField(ops[j].Value); } catch { }
                if (f == after) { before = true; break; }
            }
            if (!before) return "counter " + after.Name + " not decremented before the call";
            gravCounter = after;
            gravServiceGetter = getter;
            gravGetCount = FieldGetter<int>(after);
            gravSetCount = FieldSetter<int>(after);
            return null;
        }

        // Keep the game's refresh from running; read the game's gravity ourselves.
        static void GravityHold(object e)
        {
            if (gravMode != 1 || gravCtrl == null) return;
            gravSetCount(gravCtrl, 60);
            if (gravActive && Time.frameCount - gravRefreshFrame < 30) return;
            gravRefreshFrame = Time.frameCount;
            try
            {
                object svc = gravServiceGetter.Invoke(null, null);
                if (svc == null) return;
                gravArgs[0] = e;
                gravMethod.Invoke(svc, gravArgs);
                gravArgs[0] = null;
                gravRefreshes++;
                worldGrav = gravGetVec(e);
                haveWorldGrav = true;
            }
            catch (Exception ex)
            {
                gravMode = 3;
                GravityFail("own gravity refresh failed (" + ex.Message + "); per-frame writes only");
            }
        }

        // ---------------- no passing through the hull (1.5.4) ----------------
        // Every correction Hullwalker makes to your position (held down, pushed back from
        // the edge, lifted out of the floor, flipped onto a face) is swept first and stops
        // short of this vessel's colliders. And each frame the body's middle is compared
        // with where it was on the ship last frame: if the straight path between the two
        // crosses a collider of this vessel, something (the game's physics on a rolling
        // ship, a correction) pushed you through the hull, and you are put back.
        static Vector3 lastHullNormal = Vector3.up;
        static Vector3 tunnelPrevLocal;
        static bool haveTunnelPrev;
        static Transform tunnelShip;
        static int tunnelSaves, sweepBlocks;
        static float nextTunnelLog = -1f, nextBlockLog = -1f;

        static Vector3 BodyCenter(Transform body, Vector3 up)
        {
            return body.position + up * 0.9f;
        }

        // The point that is checked for passing through the hull: knee height, so a body
        // that ends up on the other side of a deck or wall always crosses it, while a
        // low beam over your head does not count.
        static Vector3 GuardPoint(Transform body, Vector3 up)
        {
            return body.position + up * 0.4f;
        }

        static string ColliderText(Collider c)
        {
            return c == null ? "-" : c.name + " [" + c.GetType().Name + ", layer " + c.gameObject.layer + "]";
        }

        static Collider HullBetween(Vector3 a, Vector3 b, out float dist)
        {
            dist = 0f;
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 0.02f) return null;
            int n = Physics.RaycastNonAlloc(a, d / len, hits, len, ~0, QueryTriggerInteraction.Ignore);
            Collider best = null;
            float bd = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                Collider c = hits[i].collider;
                if (c == null || IsLocalCollider(c)) continue;
                if (hits[i].distance <= 0f && hits[i].point == Vector3.zero) continue;
                Transform root = HullRoot(c);
                if (root == null || !SameVessel(root)) continue;
                if (hits[i].distance < bd) { bd = hits[i].distance; best = c; lastHullNormal = hits[i].normal; }
            }
            dist = bd;
            return best;
        }

        static bool SafeShift(Transform body, Vector3 delta, string what)
        {
            if (body == null || delta.sqrMagnitude < 1e-10f) return true;
            if (delta.sqrMagnitude > MaxShift * MaxShift) delta = delta.normalized * MaxShift; // 1.5.5: at most 1.5 m per frame
            Vector3 c = GuardPoint(body, DeckUp());
            float dist;
            Collider hit = HullBetween(c, c + delta, out dist);
            if (hit == null) { body.position += delta; return true; }
            float len = delta.magnitude;
            float keep = Mathf.Clamp01((dist - 0.35f) / len);
            body.position += delta * keep;
            sweepBlocks++;
            float now = Time.unscaledTime;
            if (now >= nextBlockLog)
            {
                nextBlockLog = now + 5f;
                LogEarly().LogInfo("Sweep: " + what + " stopped at " + ColliderText(hit) + " of " + (ship != null ? ship.name : "-") + " (moved " + (len * keep).ToString("0.00") + " of " + len.ToString("0.00") + " m; never through the hull).");
            }
            return false;
        }

        static void TunnelGuard(Transform view)
        {
            Transform body = Ride(view);
            if (!attached || ship == null || body == null || Seated(view)) { haveTunnelPrev = false; return; }
            Vector3 c = GuardPoint(body, DeckUp());
            if (haveTunnelPrev && tunnelShip == ship)
            {
                Vector3 a = ship.TransformPoint(tunnelPrevLocal);
                float dist;
                // Only a deck or ceiling face (normal within 45 deg of the deck's up), crossed
                // while moving across it: walls, steps and stair sides never count, so
                // the game's own step-up and wall sliding cannot trip it.
                Vector3 upNow = DeckUp();
                Collider hit = (a - c).sqrMagnitude < 64f && Mathf.Abs(Vector3.Dot(c - a, upNow)) >= 0.05f ? HullBetween(a, c, out dist) : null;
                if (hit != null && Mathf.Abs(Vector3.Dot(lastHullNormal, upNow)) < 0.7f) hit = null;
                if (hit != null)
                {
                    body.position += a - c;
                    c = a;
                    tunnelSaves++;
                    Rigidbody rb = body.GetComponent<Rigidbody>();
                    float dt = Mathf.Max(Time.unscaledDeltaTime, 0.001f);
                    if (rb != null && !rb.isKinematic) rb.velocity = (ship.position - prevShipPos) / dt;
                    float now = Time.unscaledTime;
                    if (now >= nextTunnelLog)
                    {
                        nextTunnelLog = now + 5f;
                        LogEarly().LogWarning("Tunnel guard: you were pushed through " + ColliderText(hit) + " of " + ship.name + "; put back on your side of the hull (" + tunnelSaves + " so far).");
                    }
                }
            }
            tunnelPrevLocal = ship.InverseTransformPoint(c);
            tunnelShip = ship;
            haveTunnelPrev = true;
        }

        // ---------------- lock onto any face: ceilings, undersides (1.5.4) ----------------
        // Only with Experimental.ShipGravity on, and only on a real vessel (MBS_E).
        //  * F9 while free (or switching the lock on): grab the nearest face of a vessel
        //    within StickDistance in any direction (up, down, front, back, sides).
        //  * Free, nothing under your feet, and your head pressed against a vessel face for
        //    0.25 s (jetpacking up to an underside): grab it.
        //  * Locked, not standing (jetpack or air), head pressed against a face that
        //    looks back down at you for 0.25 s (a ceiling): move the boots there.
        // Walking under a low ceiling never flips you: you are standing; a jump only
        // brushes it. On a grab the body turns about its middle so the feet face the
        // surface, and gravity (ShipGravity) points at it.
        static readonly Vector3[] grabDirs = new Vector3[8];
        static Transform grabRoot;
        static Vector3 grabN;
        static float grabTimer;
        static float notStanding;
        static bool lastGroundSeen;
        static int grabs;

        static bool SurfaceGrabOn() { return ShipGravity != null && ShipGravity.Value; }

        static bool FindSurface(Vector3 center, Vector3 bodyUp, int nd, float maxGap, out Transform root, out RaycastHit best, out float gap)
        {
            root = null; best = default(RaycastHit); gap = float.MaxValue;
            bool any = false;
            float underGap = float.MaxValue; RaycastHit underHit = default(RaycastHit); Transform underRoot = null;
            for (int k = 0; k < nd; k++)
            {
                Vector3 dir = grabDirs[k];
                if (dir.sqrMagnitude < 0.01f) continue;
                dir.Normalize();
                float half = Mathf.Abs(Vector3.Dot(dir, bodyUp)) > 0.7f ? 0.9f : 0.3f;
                int n = Physics.RaycastNonAlloc(center, dir, hits, half + maxGap, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    RaycastHit h = hits[i];
                    Collider c = h.collider;
                    if (c == null || IsLocalCollider(c) || InOwnBody(h)) continue;
                    if (h.distance <= 0f && h.point == Vector3.zero) continue;
                    if (Vector3.Dot(h.normal, -dir) < 0.5f) continue;
                    float g = h.distance - half;
                    // 1.5.5: a face inside your own body is yours (or you are already in the hull)
                    if (g < -0.05f) { NoteOwnSkip(c, "gap " + g.ToString("0.00") + " m, inside your body"); continue; }
                    if (g > maxGap || g >= gap) continue;
                    Transform r = HullRoot(c);
                    if (r == null || !IsEntity(r)) continue;
                    gap = g; best = h; root = r; any = true;
                    if (Vector3.Dot(dir, -bodyUp) > 0.9f) { underGap = g; underHit = h; underRoot = r; }
                }
            }
            // 1.5.7: standing (a face under your feet within 0.5 m): that face wins over a wall
            // or a ceiling next to you. 1.5.6 took the nearest face in any direction, so F9
            // switching the lock on next to a wall or a rounded block turned you 126-133 deg
            // onto it, the game pushed your capsule out of the hull ("teleport 9.6 / 14.4 m").
            if (underRoot != null && underGap <= 0.5f && best.collider != underHit.collider)
            {
                LogEarly().LogInfo("Grab: standing on " + ColliderText(underHit.collider) + " (gap " + underGap.ToString("0.00") + " m); kept it instead of " + ColliderText(best.collider) + " (gap " + gap.ToString("0.00") + " m).");
                gap = underGap; best = underHit; root = underRoot;
            }
            return any;
        }

        static bool GrabNow(string how)
        {
            if (!SurfaceGrabOn() || attached) return false;
            if (!ResolvePlayer()) return false; // also notes a new camera now, not after the grab
            RefreshOwn();
            Camera cam = Camera.main;
            Transform view = cam != null ? cam.transform : player;
            if (view == null) return false;
            Transform body = Ride(view);
            Vector3 up = body != null ? body.up : view.up;
            Vector3 c = body != null ? BodyCenter(body, up) : view.position - up * 0.75f;
            Transform fwdT = body != null ? body : view;
            grabDirs[0] = up; grabDirs[1] = -up; grabDirs[2] = fwdT.forward; grabDirs[3] = -fwdT.forward;
            grabDirs[4] = fwdT.right; grabDirs[5] = -fwdT.right; grabDirs[6] = Vector3.up; grabDirs[7] = Vector3.down;
            Transform root; RaycastHit hit; float gap;
            if (!FindSurface(c, up, 8, Mathf.Max(StickDistance.Value, 0.5f), out root, out hit, out gap))
            {
                LogEarly().LogInfo("Grab (" + how + "): no vessel face within " + Mathf.Max(StickDistance.Value, 0.5f).ToString("0.0") + " m in any direction.");
                return false;
            }
            return Grab(root, hit, gap, body, view, how);
        }

        static bool TryContactGrab(Transform view)
        {
            if (!SurfaceGrabOn() || lastGroundSeen || view == null) { grabTimer = 0f; grabRoot = null; return false; }
            Transform body = Ride(view);
            Vector3 up = body != null ? body.up : view.up;
            Vector3 c = body != null ? BodyCenter(body, up) : view.position - up * 0.75f;
            grabDirs[0] = up;
            Transform root; RaycastHit hit; float gap;
            if (!FindSurface(c, up, 1, 0.3f, out root, out hit, out gap)) { grabTimer = 0f; grabRoot = null; return false; }
            if (root != grabRoot || Vector3.Dot(hit.normal, grabN) < 0.9f) { grabRoot = root; grabN = hit.normal; grabTimer = 0f; }
            grabTimer += Time.unscaledDeltaTime;
            if (grabTimer < 0.25f) return false;
            return Grab(root, hit, gap, body, view, "head against it for " + grabTimer.ToString("0.00") + " s, nothing under your feet");
        }

        static bool TryCeilingTransfer(Transform view, int support)
        {
            if (!SurfaceGrabOn() || ship == null || view == null) return false;
            if (support == 2) { notStanding = 0f; grabTimer = 0f; grabRoot = null; return false; }
            notStanding += Time.unscaledDeltaTime;
            if (notStanding < 0.1f) return false;
            Transform body = Ride(view);
            if (body == null) return false;
            Vector3 up = DeckUp();
            Vector3 c = BodyCenter(body, up);
            grabDirs[0] = up;
            Transform root; RaycastHit hit; float gap;
            if (!FindSurface(c, up, 1, 0.3f, out root, out hit, out gap) || Vector3.Dot(hit.normal, up) > -0.5f) { grabTimer = 0f; grabRoot = null; return false; }
            if (root != grabRoot || Vector3.Dot(hit.normal, grabN) < 0.9f) { grabRoot = root; grabN = hit.normal; grabTimer = 0f; }
            grabTimer += Time.unscaledDeltaTime;
            if (grabTimer < 0.25f) return false;
            return Grab(root, hit, gap, body, view, "head against the ceiling for " + grabTimer.ToString("0.00") + " s while not standing");
        }

        static bool Grab(Transform root, RaycastHit hit, float gap, Transform body, Transform view, string how)
        {
            if (hit.collider != null && (IsLocalCollider(hit.collider) || gap < -0.05f))
            {
                LogEarly().LogInfo("Grab refused (" + how + "): " + ColliderText(hit.collider) + " is part of you.");
                grabTimer = 0f; grabRoot = null;
                return false;
            }
            if (body != null)
            {
                // 1.5.5: the flip pivots about the body's centre and then steps onto the face;
                // a grab that would move you more than 2.5 m is refused.
                Vector3 n0 = hit.normal.normalized;
                Vector3 c0 = BodyCenter(body, body.up);
                Vector3 feet0 = c0 - n0 * Vector3.Dot(c0 - hit.point, n0);
                float move = Vector3.Distance(c0, feet0 + n0 * 0.92f); // how far your centre moves
                if (move > MaxGrabMove)
                {
                    LogEarly().LogInfo("Grab refused (" + how + "): stepping onto " + ColliderText(hit.collider) + " would move you " + move.ToString("0.0") + " m (max " + MaxGrabMove.ToString("0.0") + ").");
                    grabTimer = 0f; grabRoot = null;
                    return false;
                }
            }
            bool moved = attached && ship == root;
            if (attached && ship != root) GravityRelease("moving to " + root.name);
            Vector3 n = hit.normal.normalized;
            ship = root;
            deckNormalLocal = ship.InverseTransformDirection(n);
            if (deckNormalLocal.sqrMagnitude < 0.01f) deckNormalLocal = Vector3.up;
            lastGroundCollider = hit.collider;
            Vector3 origin = BodyPoint();
            string turned = "";
            if (body != null)
            {
                // turn about the body's middle so the feet face the surface, then step
                // onto it (swept, never through it)
                Vector3 oldUp = body.up;
                Vector3 c = BodyCenter(body, oldUp);
                float ang = Vector3.Angle(oldUp, n);
                body.rotation = Swing(oldUp, n) * body.rotation;
                Vector3 feet = c - n * Vector3.Dot(c - hit.point, n);
                float d;
                if (HullBetween(c, feet + n * 0.9f, out d) == null) body.position = feet + n * 0.02f;
                else body.position = c - n * 0.9f;
                turned = ", turned " + ang.ToString("0") + " deg";
                origin = BodyPoint();
            }
            bootHeight = originKind == 1 ? Mathf.Clamp(Vector3.Dot(origin - hit.point, n), 0f, BodyBootMax) : 1.65f;
            needBootMeasure = false;
            lastOriginKind = originKind;
            prevShipRot = ship.rotation;
            prevShipPos = ship.position;
            lastSet = origin;
            haveLast = true;
            attached = true;
            misses = 0;
            airTime = 0f;
            notStanding = 0f;
            carryMode = 0;
            lastSupport = 2;
            groundFrames = 0;
            lastDetach = null;
            alertUntil = -1f;
            grabTimer = 0f;
            grabRoot = null;
            haveTunnelPrev = false;
            grabs++;
            safeLocal = ship.InverseTransformPoint(body != null ? body.position : origin);
            haveSafe = true;
            string face = Vector3.Dot(n, Vector3.up) > 0.5f ? "a floor" : Vector3.Dot(n, Vector3.up) < -0.5f ? "an underside/ceiling" : "a wall";
            grabCheck = 20;
            LogEarly().LogInfo((moved ? "Boots moved to " : "Boots locked to ") + ship.name + " (" + how + "; " + face + ", " + ColliderText(hit.collider) + ", gap " + gap.ToString("0.00") + " m" + turned
                + " about your centre; vessel " + RootHow(hit.collider) + ")");
            return true;
        }

        // ---------------- your own colliders (1.5.5) ----------------
        // 1.5.4 grabbed the player's own head collider ("HeadSphereCollider" in one test,
        // "Head" in the next, SphereCollider on layer 10, with an XRefE pointing at the ship
        // you stand on), flipped you 180 deg about it, and stood on its own body capsule
        // ("Physics", layer 15) once you were upside down. Everything under your player
        // object (the common parent of the game's player body and its camera rig:
        // Players/Player_<id>) is you, kept as a set of collider instances. The layers those
        // colliders use (not Default) also count as you for a collider that has no MBS_E
        // structure above it (its only link to a ship is an XRefE). And a hit inside your
        // own body's volume that is not part of a structure is you as well. Never a hull,
        // a deck, a grab target, a sweep stop or a steep face. Names are never used.
        static Transform ownRoot;
        static readonly HashSet<Collider> ownSet = new HashSet<Collider>();
        static int ownLayers;
        static int ownFrame = -1000;
        static Transform ownBodyKey, ownCamKey;
        static int ownSkips;
        static float nextOwnSkipLog = -1f;

        static void RefreshOwn()
        {
            Camera cam = Camera.main;
            Transform camT = cam != null ? cam.transform : player;
            Transform body = Anchor();
            if (body == null) body = bodyCache;
            int age = Time.frameCount - ownFrame;
            if (age >= 0 && age < 60 && body == ownBodyKey && camT == ownCamKey) return;
            ownFrame = Time.frameCount;
            ownBodyKey = body;
            ownCamKey = camT;
            Transform root = OwnRootOf(body, camT);
            ownSet.Clear();
            int layers = 0;
            if (root != null) AddOwn(root, ref layers);
            if (camT != null && (root == null || !camT.IsChildOf(root))) AddOwn(camT, ref layers);
            bool changed = root != ownRoot || layers != ownLayers;
            ownRoot = root;
            ownLayers = layers;
            if (changed)
            {
                string ls = "";
                for (int l = 1; l < 32; l++)
                {
                    if ((layers & (1 << l)) == 0) continue;
                    string nm = LayerName(l);
                    ls += (ls.Length > 0 ? ", " : "") + l + (nm.Length > 0 ? " '" + nm + "'" : "");
                }
                LogEarly().LogInfo("Own colliders: " + ownSet.Count + " under " + (root != null ? PathOf(root) : "-") + " (layers " + (ls.Length > 0 ? ls : "none") + "); never a hull, a deck or a grab target.");
            }
        }

        static string LayerName(int l)
        {
            try { string s = LayerMask.LayerToName(l); return s ?? ""; } catch { return ""; }
        }

        static Transform OwnRootOf(Transform body, Transform cam)
        {
            if (body == null)
            {
                // no player body found yet: the camera's top parent below the scene root
                // (what Ride moves), unless that holds a structure
                if (cam == null) return null;
                Transform top = cam;
                for (Transform t = cam.parent; t != null && t.parent != null; t = t.parent)
                {
                    if (IsEntity(t) || (ship != null && (t == ship || ship.IsChildOf(t)))) break;
                    top = t;
                }
                return top;
            }
            if (IsEntity(body) || IsShipPiece(body)) return null;
            for (Transform t = body.parent; t != null; t = t.parent)
            {
                if (t.parent == null) break;              // a scene root ("Players") holds more than you
                if (IsEntity(t) || (ship != null && (t == ship || ship.IsChildOf(t)))) break;
                if (cam != null && cam.IsChildOf(t)) return t;
            }
            // 1.5.7: the camera is not under your player (3rd person: TpvCamera/MainCamera).
            // 1.5.6 then took only the body (4 colliders instead of 15). Take your player
            // object: the highest parent below the scene root that holds no structure.
            Transform topOwn = body;
            for (Transform t = body.parent; t != null && t.parent != null; t = t.parent)
            {
                if (IsEntity(t) || (ship != null && (t == ship || ship.IsChildOf(t)))) break;
                topOwn = t;
            }
            return topOwn;
        }

        static void AddOwn(Transform t, ref int layers)
        {
            Collider[] cs = t.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cs.Length; i++)
            {
                Collider c = cs[i];
                if (c == null) continue;
                ownSet.Add(c);
                int l = c.gameObject.layer;
                if (l != 0 && !(c is CharacterController)) layers |= 1 << l;
            }
        }

        static void NoteOwnSkip(Collider c, string why)
        {
            ownSkips++;
            float now = Time.unscaledTime;
            if (now < nextOwnSkipLog) return;
            nextOwnSkipLog = now + 10f;
            LogEarly().LogInfo("Own collider skipped: " + ColliderText(c) + " at " + PathOf(c.transform) + " (" + why + "; " + ownSkips + " so far).");
        }

        // A hit inside your own body (above the knees, within the capsule's radius) on a
        // collider that is not part of a structure (no MBS_E above it) is part of you.
        static bool InOwnBody(RaycastHit h)
        {
            Collider c = h.collider;
            if (c == null) return true;
            if (h.distance <= 0f && h.point == Vector3.zero) return false;
            Transform body = Anchor();
            if (body == null) return false;
            Vector3 up = body.up;
            Vector3 rel = h.point - body.position;
            float along = Vector3.Dot(rel, up);
            if (along < 0.3f || along > 1.9f) return false;
            if ((rel - up * along).sqrMagnitude > 0.35f * 0.35f) return false;
            if (EntityAtOrAbove(c.transform) != null) return false;
            NoteOwnSkip(c, "inside your own body");
            return true;
        }

        // ---------------- vertical stability (1.5.5) ----------------
        // Don's 1.5.4 test: "hopping up and down quickly while active, stopped if I turned
        // it off". For the first ~40 s the game's player body was not found, the deck was
        // measured from the camera (2.18 m at the lock) and every frame the camera sat more
        // than 0.15 m lower (crouch, bob, smoothing, 3rd person) the "lift out of the floor"
        // correction raised your whole player object by up to 0.35 m; the game dropped it
        // again. Now: lifts only for the game's body (feet), never measured from the
        // camera, and never a lift right after a hold-down or the other way round.
        static float lastLiftTime = -10f, lastDropTime = -10f, lastSteepPush = -10f;
        static int sinkFrames;
        static int liftsUp, holdsDown, steepPushes;

        static bool VerticalOk(int sign)
        {
            float now = Time.unscaledTime;
            if (sign > 0) return now - lastDropTime >= 0.4f;
            return now - lastLiftTime >= 0.4f;
        }

        // Every 2 s while locked: how much you moved up and down, what Hullwalker did about
        // it and where your gravity came from, so the next log shows any hopping.
        static float jitStart = -1f, jitMin, jitMax, jitPrevH, jitMoved;
        static int jitPrevSign, jitReversals, jitLifts0, jitDowns0, jitPush0, jitOther0, jitHolds0;
        static bool jitHave;
        static Vector3 jitPrevLocal;

        static void SampleVertical(Transform view)
        {
            if (!attached || ship == null || view == null) { jitStart = -1f; return; }
            Transform body = Anchor();
            if (body == null) body = Ride(view);
            if (body == null) { jitStart = -1f; return; }
            Vector3 nl = deckNormalLocal.sqrMagnitude > 0.01f ? deckNormalLocal.normalized : Vector3.up;
            Vector3 local = ship.InverseTransformPoint(body.position);
            float h = Vector3.Dot(local, nl);
            float now = Time.unscaledTime;
            if (jitStart < 0f)
            {
                jitStart = now; jitMin = jitMax = h; jitPrevH = h; jitPrevSign = 0; jitReversals = 0; jitMoved = 0f;
                jitLifts0 = liftsUp; jitDowns0 = holdsDown; jitPush0 = steepPushes; jitOther0 = gravOtherRefreshes; jitHolds0 = guardHolds;
                jitPrevLocal = local; jitHave = true;
                return;
            }
            jitMin = Mathf.Min(jitMin, h); jitMax = Mathf.Max(jitMax, h);
            float dh = h - jitPrevH;
            if (Mathf.Abs(dh) > 0.01f)
            {
                int s = dh > 0f ? 1 : -1;
                if (jitPrevSign != 0 && s != jitPrevSign) jitReversals++;
                jitPrevSign = s;
                jitPrevH = h;
            }
            Vector3 flat = (local - jitPrevLocal) - nl * Vector3.Dot(local - jitPrevLocal, nl);
            jitMoved += flat.magnitude;
            jitPrevLocal = local;
            if (now - jitStart < 2f) return;
            LogEarly().LogInfo("Vertical (" + (now - jitStart).ToString("0.0") + " s): range " + ((jitMax - jitMin) * 100f).ToString("0.0") + " cm, " + jitReversals + " up/down reversals, walked " + jitMoved.ToString("0.0") + " m; Hullwalker lifted you " + (liftsUp - jitLifts0) + "x, held you down " + (holdsDown - jitDowns0) + "x, steep push-backs " + (steepPushes - jitPush0) + "x, edge holds " + (guardHolds - jitHolds0) + "x; gravity: " + GravSource() + ".");
            jitStart = -1f;
        }

        static string GravSource()
        {
            if (!gravActive) return ShipGravity != null && ShipGravity.Value ? "the game's (ship gravity not active)" : "the game's (ShipGravity off)";
            string mode = gravMode == 1 ? "ship gravity, game refresh held" : gravMode == 2 ? "ship gravity, Harmony postfix" : "ship gravity, per-frame writes only";
            return mode + (gravStepper != null ? " + physics-step writes" : "") + "; the game refreshed it " + (gravOtherRefreshes - jitOther0) + "x outside the counter (rewritten)";
        }

        // ---------------- physics-step gravity writes (1.5.5) ----------------
        // Holding the counter does not stop every refresh: the game's world update
        // (World, once per game tick in Update) also refreshes gravity for every entity
        // whose gravity id is set, the local player included (Don's logs: "the game refreshed
        // gravity although its counter was held"). A small component on the player body
        // writes ship gravity again in every physics step, as well as once per frame.
        static int gravOtherRefreshes, gravStepWrites;
        static Transform gravStepper;
        static bool gravOtherLogged;

        static void PhysicsStepWrite()
        {
            if (!gravActive || gravEntity == null || gravSetDir == null) return;
            object e = gravEntity;
            if ((gravGetDir(e) - gravLastDir).sqrMagnitude > 1e-6f)
            {
                worldGrav = gravGetVec(e);
                haveWorldGrav = true;
                gravOtherRefreshes++;
            }
            float m = gravGetMag(e);
            if (m < GravityMinStrength) return;
            if (gravMode == 1 && gravCtrl != null && gravSetCount != null) gravSetCount(gravCtrl, 60);
            gravSetDir(e, gravDown);
            gravSetVec(e, gravDown * m);
            gravLastDir = gravDown;
            gravStepWrites++;
        }

        static void EnsureStepper()
        {
            if (gravBody == null || gravStepper == gravBody) return;
            if (AttachStepper(gravBody.gameObject))
            {
                gravStepper = gravBody;
                LogEarly().LogInfo("Ship gravity: physics-step writer added to " + PathOf(gravBody) + " (ship gravity written in every physics step too).");
            }
            else gravStepper = null;
        }

        // ---------------- grab check (1.5.5) ----------------
        // After a grab the deck probe must find the face under your new feet within 20
        // frames, else the grab is undone (lock released, game gravity back).
        static int grabCheck;
        static void GrabCheck(int support)
        {
            if (grabCheck <= 0 || !attached) return;
            if (support == 2) { grabCheck = 0; return; }
            if (--grabCheck == 0) Detach("grab lost: no face of " + (ship != null ? ship.name : "-") + " under your feet 20 frames after the flip");
        }
        const float MaxGrabMove = 2.5f;
        const float MaxShift = 1.5f;

        static void Detach(string why)
        {
            GravityRelease(why);
            if (attached)
            {
                LogEarly().LogInfo("Detached: " + why);
                lastDetach = why;
            }
            attached = false;
            ship = null;
            haveLast = false;
            misses = 0;
            airTime = 0f;
            carryMode = 0;
            lastSupport = 2;
            groundFrames = 0;
            groundShip = null;
            haveSafe = false;
            alertUntil = -1f;
            haveTunnelPrev = false;
            notStanding = 0f;
            grabCheck = 0;
            sinkFrames = 0;
            jitStart = -1f;
            status = "HULLWALKER " + why;
        }

        static void Paint()
        {
            if (ShowLabel == null || !ShowLabel.Value) return;
            if (hudText == null)
            {
                try { BuildHud(); }
                catch (Exception ex) { LogEarly().LogWarning("HUD: " + ex.Message); return; }
            }
            if (hudText == null) return;
            hudText.text = status;
            hudText.color = Alerting() ? new Color(1f, 0.45f, 0.3f) : attached ? new Color(0.45f, 1f, 0.95f) : new Color(1f, 0.78f, 0.25f);
        }

        static void BuildHud()
        {
            var canvasGo = new GameObject("HullwalkerHud");
            DontDestroyOnLoad(canvasGo);
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10000;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);

            var bar = new GameObject("Bar");
            bar.transform.SetParent(canvasGo.transform, false);
            var barRect = bar.AddComponent<RectTransform>();
            barRect.anchorMin = new Vector2(0.5f, 1f);
            barRect.anchorMax = new Vector2(0.5f, 1f);
            barRect.pivot = new Vector2(0.5f, 1f);
            barRect.anchoredPosition = new Vector2(0f, -36f);
            barRect.sizeDelta = new Vector2(640f, 32f);
            var image = bar.AddComponent<RawImage>();
            image.texture = Texture2D.whiteTexture;
            image.color = new Color(0f, 0f, 0f, 0.85f);
            image.raycastTarget = false;

            var textGo = new GameObject("Label");
            textGo.transform.SetParent(bar.transform, false);
            var textRect = textGo.AddComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(8f, 0f);
            textRect.offsetMax = new Vector2(-8f, 0f);
            hudText = textGo.AddComponent<Text>();
            hudText.font = HudFont();
            hudText.fontSize = 18;
            hudText.alignment = TextAnchor.MiddleCenter;
            hudText.color = new Color(1f, 0.78f, 0.25f);
            hudText.raycastTarget = false;
            LogEarly().LogInfo(hudText.font == null ? "HUD bar created, no font" : "HUD bar created, font " + hudText.font.name);
        }

        static Font HudFont()
        {
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (font == null) font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            if (font != null) return font;
            Text[] texts = FindObjectsOfType<Text>();
            for (int i = 0; i < texts.Length; i++)
            {
                if (texts[i] != null && texts[i].font != null) return texts[i].font;
            }
            return null;
        }

        static void TickGui()
        {
            if (ShowLabel == null || !ShowLabel.Value || string.IsNullOrEmpty(status)) return;
            if (GUI.skin == null) return;
            var style = new GUIStyle(GUI.skin.box);
            style.fontSize = 18;
            style.alignment = TextAnchor.MiddleCenter;
            style.normal.textColor = attached ? new Color(0.45f, 1f, 0.95f) : new Color(1f, 0.85f, 0.2f);
            float w = 640f;
            float x = (Screen.width - w) * 0.5f;
            GUI.Box(new Rect(x, 28f, w, 28f), status, style);
        }
    }
}

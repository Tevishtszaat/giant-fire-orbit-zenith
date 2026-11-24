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
    [BepInPlugin(PluginGuid, "Hullwalker", "1.5.1")]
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
            Logger.LogInfo("Hullwalker 1.5.1 loaded. Stand on a vessel. " + ToggleKey.Value + " toggles.");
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
            Enabled.Value = !Enabled.Value;
            try { if (Instance != null) Instance.Config.Save(); }
            catch (Exception ex) { LogEarly().LogWarning("Could not save the toggle: " + ex.Message); }
            LogEarly().LogInfo(Enabled.Value ? "Lock on (saved)" : "Lock off (saved)");
            if (!Enabled.Value) Detach("toggled off");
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

            Camera cam = Camera.main;
            Transform view = cam != null ? cam.transform : player;

            if (attached && ship == null) Detach("vessel gone");

            if (attached && ship != null && view != null)
            {
                bool seated = OnShip(view);
                Quaternion shipDelta = ship.rotation * Quaternion.Inverse(prevShipRot);
                Vector3 shipMotion = ShipShift(view.position, shipDelta);
                Vector3 viewDelta = haveView ? view.position - lastView : Vector3.zero;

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

            if (attached && ship != null && view != null && !OnShip(view))
            {
                float height;
                Vector3 point;
                Vector3 origin = BodyPoint();
                int support = ProbeDeck(origin, out height, out point);
                lastSupport = support;
                bool inside = support < 2 && InsideHull(origin);
                if (support == 2)
                {
                    misses = 0;
                    airTime = 0f;
                    if (needBootMeasure || originKind != lastOriginKind)
                    {
                        bootHeight = Mathf.Clamp(height, 0f, 2.4f);
                        needBootMeasure = false;
                        lastOriginKind = originKind;
                    }
                    else
                    {
                        Transform body = Ride(view);
                        if (body != null) HoldDeck(body, height);
                    }
                    RememberSafe(view);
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
                        else RememberSafe(view);
                    }
                    else if (height > limit)
                        Detach("left the deck (" + (height - bootHeight).ToString("0.0") + " m up)");
                    else if (airTime > Mathf.Max(JumpGraceSeconds.Value, 0.1f))
                        Detach("airborne " + airTime.ToString("0.0") + " s");
                }
                else if (Guarding() && GuardEdge(view, origin))
                {
                    misses = 0;
                    lastSupport = 1;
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

            if (!attached || ship == null)
            {
                if (!TrySampleHull())
                    SetStatus(lastDetach != null ? "HULLWALKER free (" + lastDetach + ")" : "HULLWALKER searching");
            }

            if (attached && ship != null)
            {
                prevShipRot = ship.rotation;
                prevShipPos = ship.position;
                SetStatus(Alerting()
                    ? "Mag boots engaged \u2014 press " + ToggleKey.Value + " to disengage and leave the hull"
                    : "HULLWALKER boots  " + ship.name);
            }
            if (view != null)
            {
                lastView = view.position;
                haveView = true;
            }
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

        static void Alert(string what)
        {
            guardHolds++;
            float now = Time.unscaledTime;
            alertUntil = now + 2.5f;
            if (now >= nextAlertLog)
            {
                nextAlertLog = now + 5f;
                LogEarly().LogInfo("Edge guard: " + what + " (" + ToggleKey.Value + " lets go).");
            }
        }

        // EdgeGuard, nothing of this vessel under the feet. Still over the vessel
        // (a hole in the floor, a gap, a hangar) -> fine. Stepped onto another vessel
        // (a docked ship) -> let go so that one locks. Otherwise push the body back to
        // the last spot over this vessel, keeping any height it has.
        static bool GuardEdge(Transform view, Vector3 origin)
        {
            Transform body = Ride(view);
            if (body == null || ship == null || !haveSafe) return false;
            Vector3 up = DeckUp();
            if (HitsVesselWide(origin + up * 0.3f, -up, 60f)) return true;
            Transform other;
            Vector3 p, n;
            float h;
            if (ProbeGround(origin, out other, out p, out n, out h) && other != null && !SameVessel(other))
            {
                Detach("stepped onto " + other.name);
                return true;
            }
            Vector3 local = ship.InverseTransformPoint(body.position);
            Vector3 nl = deckNormalLocal.sqrMagnitude > 0.01f ? deckNormalLocal.normalized : Vector3.up;
            float hNow = Vector3.Dot(local, nl);
            float hSafe = Vector3.Dot(safeLocal, nl);
            Vector3 target = safeLocal + nl * (Mathf.Max(hNow, hSafe) - hSafe);
            body.position = ship.TransformPoint(target);
            Alert("held you on " + ship.name);
            return true;
        }

        static void HoldDown(Transform view, float excess)
        {
            Transform body = Ride(view);
            if (body == null) return;
            body.position -= DeckUp() * excess;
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
                    + best.ToString("0.00") + " m below, vessel " + (root != null ? root.name : "none") + ", locked to " + (ship != null ? ship.name : "-");
            }
            catch (Exception ex) { return "probe failed: " + ex.Message; }
        }

        static bool HitsVesselWide(Vector3 from, Vector3 dir, float reach)
        {
            if (HitsVessel(from, dir, reach)) return true;
            Vector3 a, b;
            Tangents(dir, out a, out b);
            return HitsVessel(from + a * 0.35f, dir, reach) || HitsVessel(from - a * 0.35f, dir, reach)
                || HitsVessel(from + b * 0.35f, dir, reach) || HitsVessel(from - b * 0.35f, dir, reach);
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

        static bool HitsVessel(Vector3 from, Vector3 dir, float reach)
        {
            int n = Physics.RaycastNonAlloc(from, dir, hits, reach, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = hits[i].collider;
                if (c == null || IsMeshHull(c) || IsLocalCollider(c)) continue;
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
            Camera cam = Camera.main;
            Transform body = LocalBody();
            if (cam != null && body != null && Vector3.Distance(body.position, cam.transform.position) < 3f)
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
            Transform body = bodyCache;
            if (body != null && (col.transform == body || col.transform.IsChildOf(body))) return true;
            if (player != null && (col.transform == player || col.transform.IsChildOf(player))) return true;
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
                    if (hit.collider == null || IsMeshHull(hit.collider) || IsLocalCollider(hit.collider)) continue;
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
                    if (hit.collider == null || IsMeshHull(hit.collider) || IsLocalCollider(hit.collider)) continue;
                    if (Vector3.Dot(hit.normal, -down) < 0.65f) continue;
                    if (hit.distance >= best) continue;
                    Transform root = HullRoot(hit.collider);
                    if (root == null) continue;
                    best = hit.distance;
                    found = root;
                    point = hit.point;
                    normal = hit.normal;
                    height = Vector3.Dot(origin - hit.point, hit.normal);
                }
                }
                if (found != null) break;
            }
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
            bootHeight = Mathf.Clamp(Vector3.Dot(origin - foundPoint, nrm), 0f, 2.4f);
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
            LogEarly().LogInfo("Boots locked to " + ship.name + " (deck " + bootHeight.ToString("0.00") + " m below " + (originKind == 1 ? "body" : "camera") + ")");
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
        static void HoldDeck(Transform body, float above)
        {
            if (ship == null) return;
            if (above >= bootHeight - 0.15f) return;
            if (above < bootHeight - 1.5f) return;
            Vector3 up = DeckUp();
            body.position += up * Mathf.Min(bootHeight - above, 0.35f);
        }

        static bool IsShipPiece(Transform t)
        {
            if (t == null || ship == null) return false;
            if (t == ship) return true;
            if (ship.IsChildOf(t) || t.IsChildOf(ship)) return true;
            return false;
        }

        static void Detach(string why)
        {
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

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
    /// Deck lock for Empyrion. LateUpdate, after the vessel and the player motor
    /// have both stepped, rewrites the local avatar so the feet stay in ship space.
    /// </summary>
    [BepInPlugin(PluginGuid, "Hullwalker", "1.4.6")]
    [DefaultExecutionOrder(32000)]
    public class HullwalkerPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "dev.hullwalker";

        static ConfigEntry<bool> Enabled;
        static ConfigEntry<bool> ShowLabel;
        static ConfigEntry<KeyboardShortcut> ToggleKey;
        static ConfigEntry<float> StickDistance;
        static ConfigEntry<int> MissFrames;

        static readonly HashSet<string> Noted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> Resolving = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static Dictionary<string, string> ModDlls;
        static BepInEx.Logging.ManualLogSource EarlyLog;
        static bool RoslynPatched;
        static bool ScriptResolvePatched;
        static bool InRoslynGuard;

        static Transform player;
        static Transform ship;
        static Vector3 localPoint;
        static Quaternion prevShipRot = Quaternion.identity;
        static Vector3 prevShipPos = Vector3.zero;
        static Vector3 deckLocal;
        static Vector3 deckNormalLocal = Vector3.up;
        static float bootHeight = 1.65f;
        static bool haveDeck;
        static Vector3 lastSet = Vector3.zero;
        static bool attached;
        static bool haveLast;
        static Vector3 lastSuitPos;
        static bool haveSuitPos;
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
            MissFrames = Config.Bind("General", "MissFrames", 8, "Ray misses before detach.");
            if (!Enabled.Value)
            {
                Enabled.Value = true;
                Logger.LogInfo("Lock was saved off by F8. Turning it back on.");
            }
            AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
            PreloadModDlls();
            try { TryPatchRoslyn(); }
            catch (Exception ex) { Logger.LogWarning("Roslyn patch failed: " + ex.Message); }
            try { TryPatchScriptResolve(); }
            catch (Exception ex) { Logger.LogWarning("Resolve patch failed: " + ex.Message); }
            Logger.LogInfo("Hullwalker 1.4.6 loaded. Stand on a vessel. " + ToggleKey.Value + " toggles.");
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
            LogEarly().LogInfo(Enabled.Value ? "Lock on" : "Lock off");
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

        static void TickLate()
        {
            if (!Enabled.Value)
            {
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

            if (attached && ship != null)
            {
                Camera cam = Camera.main;
                Transform view = cam != null ? cam.transform : player;
                if (view != null && !OnShip(view))
                {
                    Quaternion shipDelta = ship.rotation * Quaternion.Inverse(prevShipRot);
                    Vector3 shipMotion = ShipShift(view.position, shipDelta);
                    if (!ViewAlreadyOnShip(view, shipMotion))
                    {
                        Transform body = Ride(view);
                        if (body != null)
                        {
                            Carry(body, shipMotion);
                            HoldDeck(body);
                        }
                    }
                }
            }

            if (!attached || ship == null)
            {
                if (!TrySampleHull()) SetStatus("HULLWALKER searching");
            }

            if (attached && ship != null)
            {
                Camera cam = Camera.main;
                Transform body = cam != null ? Ride(cam.transform) : null;
                if (body != null)
                {
                    localPoint = ship.InverseTransformPoint(body.position);
                    lastSet = body.position;
                    haveLast = true;
                }
                prevShipRot = ship.rotation;
                prevShipPos = ship.position;
                if (cam != null)
                {
                    lastView = cam.transform.position;
                    haveView = true;
                }
                SetStatus("HULLWALKER boots  " + ship.name);
            }
            Transform suitEnd = Suit();
            if (suitEnd != null)
            {
                lastSuitPos = suitEnd.position;
                haveSuitPos = true;
            }
            else haveSuitPos = false;
            Paint();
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
                Detach("camera");
                LogEarly().LogInfo("Tracking the camera.");
            }
            return true;
        }

        static int suitFrame = -1;
        static Transform suitCache;

        static Transform Suit()
        {
            if (suitFrame == Time.frameCount) return suitCache;
            suitFrame = Time.frameCount;
            Camera cam = Camera.main;
            suitCache = cam != null ? FindSuit(cam) : null;
            return suitCache;
        }

        static Vector3 BodyPoint()
        {
            Camera cam = Camera.main;
            Transform suit = Suit();
            if (cam != null && suit != null && Vector3.Distance(suit.position, cam.transform.position) < 12f)
                return suit.position;
            if (cam != null) return cam.transform.position;
            return player != null ? player.position : Vector3.zero;
        }

        static Transform HullUnder(Vector3 point)
        {
            Vector3 down = attached && ship != null ? -ship.up : Vector3.down;
            Vector3 origin = point + (-down) * 1.6f;
            float reach = Mathf.Max(StickDistance.Value, 12f);
            int n = Physics.RaycastNonAlloc(origin, down, hits, reach, ~0, QueryTriggerInteraction.Collide);
            float best = float.MaxValue;
            Transform found = null;
            for (int i = 0; i < n; i++)
            {
                if (hits[i].collider == null) continue;
                if (hits[i].distance >= best) continue;
                Transform root = HullRoot(hits[i].collider);
                if (root == null) continue;
                best = hits[i].distance;
                found = root;
            }
            return found;
        }

        static Transform FindSuit(Camera cam)
        {
            SkinnedMeshRenderer[] meshes = FindObjectsOfType<SkinnedMeshRenderer>();
            Transform mesh = null;
            float meshD = 8f;
            Vector3 from = cam.transform.position;
            for (int i = 0; i < meshes.Length; i++)
            {
                SkinnedMeshRenderer skin = meshes[i];
                if (skin == null || !skin.enabled || !skin.gameObject.activeInHierarchy) continue;
                if (skin.bounds.size.magnitude > 5f) continue;
                float d = Vector3.Distance(skin.bounds.center, from);
                if (d < meshD)
                {
                    meshD = d;
                    mesh = skin.transform;
                }
            }
            if (mesh == null) return null;
            Transform top = mesh;
            while (top.parent != null && top.parent != top.root)
            {
                Renderer[] rs = top.parent.GetComponentsInChildren<Renderer>();
                bool huge = false;
                for (int i = 0; i < rs.Length; i++)
                {
                    if (rs[i] != null && rs[i].bounds.size.magnitude > 20f) { huge = true; break; }
                }
                if (huge) break;
                top = top.parent;
            }
            if (top == cam.transform) return null;
            return top;
        }

        static bool TrySampleHull()
        {
            Vector3 origin = BodyPoint();
            Vector3 foundPoint = Vector3.zero;
            Vector3 foundNormal = Vector3.up;
            Transform found = null;
            if (!CastDeck(origin, ref found, ref foundPoint, ref foundNormal, false))
            {
                if (!loggedMiss)
                {
                    loggedMiss = true;
                    LogEarly().LogInfo("No hull under avatar.");
                }
                return false;
            }
            loggedMiss = false;
            if (!attached)
            {
                ship = found;
                Vector3 nrm = foundNormal;
                if (Vector3.Dot(origin - foundPoint, nrm) < 0f) nrm = -nrm;
                deckNormalLocal = ship.InverseTransformDirection(nrm);
                if (deckNormalLocal.sqrMagnitude < 0.01f) deckNormalLocal = Vector3.up;
                bootHeight = Mathf.Clamp(Vector3.Dot(origin - foundPoint, nrm), 0.9f, 2.2f);
                deckLocal = ship.InverseTransformPoint(foundPoint);
                haveDeck = true;
                localPoint = ship.InverseTransformPoint(origin);
                prevShipRot = ship.rotation;
                prevShipPos = ship.position;
                lastSet = origin;
                haveLast = true;
                attached = true;
                misses = 0;
                LogEarly().LogInfo("Boots locked to " + ship.name);
            }
            return true;
        }

        static bool CastDeck(Vector3 origin, ref Transform found, ref Vector3 foundPoint, ref Vector3 foundNormal, bool floorOnly)
        {
            Vector3 deckUp = Vector3.up;
            if (ship != null)
            {
                deckUp = ship.TransformDirection(deckNormalLocal);
                if (deckUp.sqrMagnitude < 0.01f) deckUp = ship.up;
                if (deckUp.sqrMagnitude < 0.01f) deckUp = Vector3.up;
                deckUp.Normalize();
            }
            Camera cam = Camera.main;
            Transform suit = Suit();
            Vector3[] dirs = new Vector3[4];
            int n = 0;
            if (floorOnly)
            {
                dirs[n++] = -deckUp;
            }
            else
            {
                if (cam != null) dirs[n++] = -cam.transform.up;
                if (suit != null) dirs[n++] = -suit.up;
                dirs[n++] = Vector3.down;
                if (ship != null) dirs[n++] = -ship.up;
            }
            float reach = floorOnly ? 4f : Mathf.Max(StickDistance.Value, 24f);
            float best = float.MaxValue;
            bool any = false;
            QueryTriggerInteraction triggers = floorOnly ? QueryTriggerInteraction.Ignore : QueryTriggerInteraction.Collide;
            for (int d = 0; d < n; d++)
            {
                Vector3 down = dirs[d];
                if (down.sqrMagnitude < 0.01f) continue;
                down.Normalize();
                Vector3 from = floorOnly ? origin + deckUp * 1.2f : origin - down * 2f;
                int hitsN = Physics.RaycastNonAlloc(from, down, hits, reach, ~0, triggers);
                for (int i = 0; i < hitsN; i++)
                {
                    RaycastHit hit = hits[i];
                    if (hit.collider == null || IsMeshHull(hit.collider)) continue;
                    if (floorOnly && Vector3.Dot(hit.normal, deckUp) < 0.65f) continue;
                    if (hit.distance >= best) continue;
                    Transform root = HullRoot(hit.collider);
                    if (root == null) continue;
                    if (attached && ship != null && !SameVessel(root)) continue;
                    best = hit.distance;
                    found = root;
                    foundPoint = hit.point;
                    foundNormal = hit.normal;
                    any = true;
                }
            }
            return any;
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

        static Transform HullRoot(Collider col)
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
            t = col.transform;
            Transform rigid = null;
            while (t != null && t != t.root)
            {
                if (player != null && t == player) return null;
                Rigidbody body = t.GetComponent<Rigidbody>();
                if (body != null) rigid = t;
                t = t.parent;
            }
            return rigid != null ? rigid : col.transform;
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

        static Vector3 ShipShift(Vector3 from, Quaternion shipDelta)
        {
            if (!haveView || ship == null) return Vector3.zero;
            Vector3 carried = ship.position + shipDelta * (lastView - prevShipPos);
            return carried - lastView;
        }

        static bool ViewAlreadyOnShip(Transform view, Vector3 shipMotion)
        {
            if (!haveView || view == null) return false;
            if (shipMotion.sqrMagnitude < 0.0001f) return false;
            Vector3 leftover = (view.position - lastView) - shipMotion;
            return leftover.sqrMagnitude < 0.64f;
        }

        static void Carry(Transform body, Vector3 shipMotion)
        {
            if (!haveLast || ship == null || body == ship) return;
            if (ship.IsChildOf(body)) return;
            if (body.GetComponent<Camera>() != null) return;
            Vector3 jumped = body.position - lastSet;
            if (jumped.sqrMagnitude > 64f || shipMotion.sqrMagnitude > 400f) return;
            if (shipMotion.sqrMagnitude <= 0f) return;
            body.position += shipMotion;
        }

        static bool SameVessel(Transform root)
        {
            if (root == null || ship == null) return false;
            if (root == ship || root.IsChildOf(ship) || ship.IsChildOf(root)) return true;
            return root.parent != null && root.parent == ship.parent && root.parent != root.root;
        }

        static void HoldDeck(Transform body)
        {
            if (ship == null) return;
            Vector3 feet = BodyPoint();
            Transform found = null;
            Vector3 point = Vector3.zero;
            Vector3 normal = Vector3.up;
            if (!CastDeck(feet, ref found, ref point, ref normal, true)) return;
            Vector3 up = ship.TransformDirection(deckNormalLocal);
            if (up.sqrMagnitude < 0.01f) up = normal;
            up.Normalize();
            float above = Vector3.Dot(feet - point, up);
            if (above >= bootHeight - 0.15f) return;
            if (above < -1.5f) return;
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
            if (attached) LogEarly().LogInfo("Detached: " + why);
            attached = false;
            ship = null;
            haveLast = false;
            haveDeck = false;
            misses = 0;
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
            hudText.color = attached ? new Color(0.45f, 1f, 0.95f) : new Color(1f, 0.78f, 0.25f);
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

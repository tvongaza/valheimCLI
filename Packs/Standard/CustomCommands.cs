using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace valheimCLI
{
    public static class CustomCommands
    {
        private static readonly FieldInfo? ProfilesField = typeof(FejdStartup).GetField("m_profiles", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo? ProfileIndexField = typeof(FejdStartup).GetField("m_profileIndex", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo? WorldField = typeof(FejdStartup).GetField("m_world", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly MethodInfo? SetSelectedProfileMethod = typeof(FejdStartup).GetMethod("SetSelectedProfile", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo? GameFirstSpawnField = typeof(Game).GetField("m_firstSpawn", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo? GameInIntroField = typeof(Game).GetField("m_inIntro", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo? GameRequestRespawnField = typeof(Game).GetField("m_requestRespawn", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo? StoreGuiTraderField = typeof(StoreGui).GetField("m_trader", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo? MinimapLargeZoomField = typeof(Minimap).GetField("m_largeZoom", BindingFlags.Instance | BindingFlags.NonPublic);

        public static void Register()
        {
            RouteController.Register();
            BuildCommands.Register();
            CartCommands.Register();
            AsyncCommands.Register();
            CinematicCamera.Register();
            new Terminal.ConsoleCommand("cli_create_character", "Create and select a local character: cli_create_character <name> [--replace] [--local] [--skip-intro]. --skip-intro saves it as already spawned once, so it lands at the start without the valkyrie intro", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_create_character <name> [--replace] [--local] [--skip-intro]");
                    return;
                }

                string characterName = args[1].Trim();
                bool replace = false;
                bool forceLocal = false;
                bool skipIntro = false;
                for (int i = 2; i < args.Length; i++)
                {
                    replace |= args[i].Equals("--replace", StringComparison.OrdinalIgnoreCase);
                    forceLocal |= args[i].Equals("--local", StringComparison.OrdinalIgnoreCase);
                    skipIntro |= args[i].Equals("--skip-intro", StringComparison.OrdinalIgnoreCase);
                }

                forceLocal |= replace;
                CreateCharacter(characterName, replace, forceLocal, skipIntro, args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_select_character", "Select an existing character: cli_select_character <name-or-filename>", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_select_character <name-or-filename>");
                    return;
                }

                SelectCharacter(args[1].Trim(), args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_goto_location", "Teleport to a location by prefab name", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_goto_location <location_prefab_name>");
                    return;
                }

                GotoLocation(args[1], args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_teleport", "Teleport the player to exact coordinates: cli_teleport <x> <y> <z> [instant]. 'instant' skips the distant-teleport fade and its several-second landing delay", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 4 ||
                    !float.TryParse(args[1], out float teleportX) ||
                    !float.TryParse(args[2], out float teleportY) ||
                    !float.TryParse(args[3], out float teleportZ))
                {
                    args.Context.AddString("Usage: cli_teleport <x> <y> <z> [instant]");
                    return;
                }

                bool instant = args.Length > 4 && string.Equals(args[4], "instant", StringComparison.OrdinalIgnoreCase);
                TeleportPlayer(new Vector3(teleportX, teleportY, teleportZ), args.Context.AddString, !instant);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_find_locations", "Find placed locations by prefab or group text: cli_find_locations <text> [limit]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_find_locations <text> [limit]");
                    return;
                }

                int limit = 20;
                if (args.Length >= 3)
                {
                    int.TryParse(args[2], out limit);
                }

                FindLocations(args[1], Math.Max(1, limit), args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_interact_nearest", "Interact with the nearest interactable object", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                float radius = 30f;
                if (args.Length >= 2)
                {
                    float.TryParse(args[1], out radius);
                }

                Player player = Player.m_localPlayer;
                if (player == null)
                {
                    args.Context.AddString("ERROR: No local player found");
                    return;
                }

                Vector3 playerPos = player.transform.position;
                Collider[] colliders = Physics.OverlapSphere(playerPos, radius);

                float closestDistance = float.MaxValue;
                Interactable? closestInteractable = null;
                string closestName = "";

                foreach (Collider collider in colliders)
                {
                    Interactable interactable = collider.GetComponentInParent<Interactable>();
                    if (interactable == null)
                        continue;

                    // Skip the player itself
                    if (interactable is Player)
                        continue;

                    float distance = Vector3.Distance(playerPos, collider.transform.position);
                    if (distance < closestDistance)
                    {
                        closestDistance = distance;
                        closestInteractable = interactable;
                        closestName = collider.gameObject.name;
                    }
                }

                if (closestInteractable != null)
                {
                    bool result = closestInteractable.Interact(player, false, false);
                    args.Context.AddString($"OK: Interacted with {closestName} (distance: {closestDistance:F1}m, result: {result})");
                }
                else
                {
                    args.Context.AddString($"ERROR: No interactable found within {radius}m");
                }
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_pick_nearest", "Pick the nearest pickable item by prefab/name: cli_pick_nearest <name> [radius]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_pick_nearest <name> [radius]");
                    return;
                }

                float radius = 80f;
                if (args.Length >= 3)
                {
                    float.TryParse(args[2], out radius);
                }

                PickNearest(args[1], radius, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_spawn_near", "Spawn a prefab near the local player: cli_spawn_near <prefab> [count] [level] [radius]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_spawn_near <prefab> [count] [level] [radius]");
                    return;
                }

                int count = 1;
                if (args.Length >= 3)
                {
                    int.TryParse(args[2], out count);
                }

                int level = 1;
                if (args.Length >= 4)
                {
                    int.TryParse(args[3], out level);
                }

                float radius = 3f;
                if (args.Length >= 5)
                {
                    float.TryParse(args[4], out radius);
                }

                SpawnNear(args[1], count, level, radius, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_spawn_at", "Spawn a prefab at world coordinates: cli_spawn_at <prefab> <x> <y> <z> [count] [level] [radius]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 5)
                {
                    args.Context.AddString("Usage: cli_spawn_at <prefab> <x> <y> <z> [count] [level] [radius]");
                    return;
                }

                if (!float.TryParse(args[2], out float x) || !float.TryParse(args[3], out float y) || !float.TryParse(args[4], out float z))
                {
                    args.Context.AddString("ERROR: Invalid coordinates");
                    return;
                }

                int count = 1;
                if (args.Length >= 6)
                {
                    int.TryParse(args[5], out count);
                }

                int level = 1;
                if (args.Length >= 7)
                {
                    int.TryParse(args[6], out level);
                }

                float radius = 3f;
                if (args.Length >= 8)
                {
                    float.TryParse(args[7], out radius);
                }

                SpawnAt(args[1], x, y, z, count, level, radius, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_spawn_frozen", "Spawn frozen damageable creatures in front of the local player: cli_spawn_frozen <prefab> [count] [level] [distance] [spacing]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_spawn_frozen <prefab> [count] [level] [distance] [spacing]");
                    return;
                }

                int count = 1;
                if (args.Length >= 3)
                {
                    int.TryParse(args[2], out count);
                }

                int level = 1;
                if (args.Length >= 4)
                {
                    int.TryParse(args[3], out level);
                }

                float distance = 12f;
                if (args.Length >= 5)
                {
                    float.TryParse(args[4], out distance);
                }

                float spacing = 3f;
                if (args.Length >= 6)
                {
                    float.TryParse(args[5], out spacing);
                }

                SpawnFrozenNear(args[1], count, level, distance, spacing, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_nearby_prefabs", "List prefab objects within a radius of the local player, with each one's ZDO id and owner: cli_nearby_prefabs [radius]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                float radius = 2f;
                if (args.Length >= 2)
                {
                    if (!CommandArguments.TryRadius(args[1], out radius))
                    {
                        args.Context.AddString("ERROR: radius must be finite, greater than zero and at most 1024");
                        return;
                    }
                }

                ListNearbyPrefabs(radius, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_prefabs_at", "List prefab objects near a world coordinate, independent of where the player stands, with each one's ZDO id and owner: cli_prefabs_at <x> <y> <z> [radius=30]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 4 ||
                    !CommandArguments.TryFiniteFloat(args[1], out float atX) ||
                    !CommandArguments.TryFiniteFloat(args[2], out float atY) ||
                    !CommandArguments.TryFiniteFloat(args[3], out float atZ))
                {
                    args.Context.AddString("Usage: cli_prefabs_at <x> <y> <z> [radius=30]");
                    return;
                }

                float atRadius = 30f;
                if (args.Length >= 5)
                {
                    if (!CommandArguments.TryRadius(args[4], out atRadius))
                    {
                        args.Context.AddString("ERROR: radius must be finite, greater than zero and at most 1024");
                        return;
                    }
                }

                ListPrefabsAt(new Vector3(atX, atY, atZ), Mathf.Clamp(atRadius, 0.5f, 60f), args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_destroy_nearby_prefabs", "Destroy net objects near the player whose prefab name contains a pattern: cli_destroy_nearby_prefabs <pattern> [radius=15]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_destroy_nearby_prefabs <pattern> [radius=15]");
                    return;
                }

                float destroyRadius = 15f;
                if (args.Length >= 3)
                {
                    if (!CommandArguments.TryFiniteFloat(args[2], out destroyRadius))
                    {
                        args.Context.AddString("ERROR: radius must be a number. Usage: cli_destroy_nearby_prefabs <pattern> [radius=15]");
                        return;
                    }
                }

                DestroyNearbyPrefabs(args[1], DestroyAtRequest.ClampRadius(destroyRadius), args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_destroy_prefabs_at", "Destroy net objects around a loaded point (the player stays where it is) whose prefab name contains any of the patterns: cli_destroy_prefabs_at <x> <y> <z> <pattern[,pattern...]> [radius=15]. Counts are reported per pattern; an area that is not loaded is refused", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (!DestroyAtRequest.TryParse(args.Args, out DestroyAtRequest request, out string error))
                {
                    args.Context.AddString(error);
                    return;
                }

                DestroyPrefabsAt(request, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_destroy_nearby_characters", "Destroy nearby non-player characters by prefab/name: cli_destroy_nearby_characters <name|*> [radius]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_destroy_nearby_characters <name|*> [radius]");
                    return;
                }

                float radius = 40f;
                if (args.Length >= 3)
                {
                    float.TryParse(args[2], out radius);
                }

                DestroyNearbyCharacters(args[1], radius, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_set_nearby_character_health", "Set nearby non-player character health by prefab/name: cli_set_nearby_character_health <name|*> <health> [radius]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 3 || !float.TryParse(args[2], out float health))
                {
                    args.Context.AddString("Usage: cli_set_nearby_character_health <name|*> <health> [radius]");
                    return;
                }

                float radius = 40f;
                if (args.Length >= 4)
                {
                    float.TryParse(args[3], out radius);
                }

                SetNearbyCharacterHealth(args[1], health, radius, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_freeze_nearest_character", "Freeze the nearest damageable non-player character: cli_freeze_nearest_character <name> [radius]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_freeze_nearest_character <name> [radius]");
                    return;
                }

                float radius = 30f;
                if (args.Length >= 3)
                {
                    float.TryParse(args[2], out radius);
                }

                FreezeNearestCharacter(args[1], radius, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_aim_at", "Aim the local player at world coordinates: cli_aim_at <x> <y> <z>", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 4 ||
                    !float.TryParse(args[1], out float x) ||
                    !float.TryParse(args[2], out float y) ||
                    !float.TryParse(args[3], out float z))
                {
                    args.Context.AddString("Usage: cli_aim_at <x> <y> <z>");
                    return;
                }

                AimAtPoint(new Vector3(x, y, z), args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_aim_at_nearest_character", "Aim the local player at the nearest non-player character: cli_aim_at_nearest_character <name> [radius] [heightOffset]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_aim_at_nearest_character <name> [radius] [heightOffset]");
                    return;
                }

                float radius = 50f;
                if (args.Length >= 3)
                {
                    float.TryParse(args[2], out radius);
                }

                float heightOffset = 0.8f;
                if (args.Length >= 4)
                {
                    float.TryParse(args[3], out heightOffset);
                }

                AimAtNearestCharacter(args[1], radius, heightOffset, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_fire_current_weapon", "Fire the equipped weapon through normal player controls: cli_fire_current_weapon [holdSeconds] [waitLoadedSeconds]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                float holdSeconds = 0.15f;
                if (args.Length >= 2)
                {
                    float.TryParse(args[1], out holdSeconds);
                }

                float waitLoadedSeconds = 4f;
                if (args.Length >= 3)
                {
                    float.TryParse(args[2], out waitLoadedSeconds);
                }

                FireCurrentWeapon(holdSeconds, waitLoadedSeconds, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_hold_attack", "Hold primary attack so melee combos chain fluidly: cli_hold_attack [seconds]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                float seconds = 3f;
                if (args.Length >= 2)
                {
                    float.TryParse(args[1], out seconds);
                }

                HoldAttack(seconds, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_set_camera_shake", "Set camera shake intensity (0 disables, 1 is vanilla): cli_set_camera_shake <intensity>", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2 || !float.TryParse(args[1], out float intensity))
                {
                    args.Context.AddString("Usage: cli_set_camera_shake <intensity>");
                    return;
                }

                GameCamera camera = GameCamera.instance;
                if (camera == null)
                {
                    args.Context.AddString("ERROR: GameCamera not available");
                    return;
                }

                camera.m_shakeIntensity = Mathf.Clamp(intensity, 0f, 5f);
                args.Context.AddString($"OK: camera shake intensity set to {camera.m_shakeIntensity:F2}");
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_freefly_pose", "Place the free-fly camera at a position looking at a target (enables freefly, zero smoothing): cli_freefly_pose <x> <y> <z> <lookX> <lookY> <lookZ>", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 7 ||
                    !float.TryParse(args[1], out float camX) ||
                    !float.TryParse(args[2], out float camY) ||
                    !float.TryParse(args[3], out float camZ) ||
                    !float.TryParse(args[4], out float lookX) ||
                    !float.TryParse(args[5], out float lookY) ||
                    !float.TryParse(args[6], out float lookZ))
                {
                    args.Context.AddString("Usage: cli_freefly_pose <x> <y> <z> <lookX> <lookY> <lookZ>");
                    return;
                }

                FreeFlyPose(new Vector3(camX, camY, camZ), new Vector3(lookX, lookY, lookZ), args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_freefly_release", "Turn the free-fly camera off and return it to the player", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                GameCamera camera = GameCamera.instance;
                if (camera == null)
                {
                    args.Context.AddString("ERROR: GameCamera not available");
                    return;
                }

                CinematicCamera.StopForManualPose();
                if (camera.m_freeFly)
                {
                    camera.ToggleFreeFly();
                }

                args.Context.AddString("OK: freefly off, camera returned to the player");
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_screenshot", "Save a PNG of the current game view: cli_screenshot [name|path] [supersize=1]. A bare name goes to <save data>/valheimCLI/screenshots/<world>/<name>.png", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                string name = args.Length >= 2 ? args[1] : DateTime.Now.ToString("yyyyMMdd-HHmmss");
                int supersize = 1;
                if (args.Length >= 3 && (!int.TryParse(args[2], out supersize) || supersize < 1 || supersize > 4))
                {
                    args.Context.AddString("Usage: cli_screenshot [name|path] [supersize=1..4]");
                    return;
                }

                string path = ResolveScreenshotPath(name);
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                ScreenCapture.CaptureScreenshot(path, supersize);
                args.Context.AddString($"OK: screenshot queued path={path} size={Screen.width * supersize}x{Screen.height * supersize}");
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_screenshot_path64", "Save a PNG at an absolute UTF-8 path encoded as one base64url token: cli_screenshot_path64 <path64> [supersize=1..4]. For owned test evidence only", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length is < 2 or > 3 || !ScreenshotPath64.TryDecode(args[1], out string path) ||
                    args.Length == 3 && (!int.TryParse(args[2], out int parsed) || parsed is < 1 or > 4))
                {
                    args.Context.AddString("Usage: cli_screenshot_path64 <absolute-png-path64> [supersize=1..4]");
                    return;
                }
                int supersize = args.Length == 3 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 1;
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                ScreenCapture.CaptureScreenshot(path, supersize);
                args.Context.AddString($"OK: screenshot queued path={path} size={Screen.width * supersize}x{Screen.height * supersize}");
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_generator_at", "Read the world generator at up to 16 points without creating a dump: cli_generator_at <x> <z> [<x> <z> ...]. Returns height (GetHeight), blended_height (the zone heightmap's ground before terrain modifiers; exact at whole-metre vertices), biome, river, river width and unitless base height at each point, at full float precision", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                string[] words = Enumerable.Range(0, args.Length).Select(index => args[index]).ToArray();
                if (!GeneratorPointRequest.TryParse(words, out List<float[]> points))
                {
                    args.Context.AddString("Usage: cli_generator_at <x> <z> [<x> <z> ...] (1..16 points inside the world square)");
                    return;
                }
                GeneratorAt(points, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_world_dump", "Sample the world generator to CSV for offline analysis: cli_world_dump [step=50] [dir] [--window cx,cz,half]. Writes world.csv (x,z,height,biome,river,river_width,base_height,blended_height, full float precision) over the full map plus locations.csv (name,x,z,radius); with --window it writes one window file and no locations. Samples sit on the world lattice (-10000 + i*step), so step 8 lands on the pathfinding cells and step 128 on the island grid. Step 5..1000, or 1..1000 with --window", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                const string usage = "Usage: cli_world_dump [step=50] [dir] [--window cx,cz,half]";
                int step = 50;
                string? dir = null;
                float? centerX = null, centerZ = null, half = null;
                int positional = 0;

                for (int i = 1; i < args.Length; i++)
                {
                    string arg = args[i];
                    if (arg.Equals("--window", StringComparison.OrdinalIgnoreCase))
                    {
                        if (i + 1 >= args.Length || centerX.HasValue)
                        {
                            args.Context.AddString(usage);
                            return;
                        }

                        if (!WorldDumpGrid.TryParseWindow(args[++i], out float cx, out float cz, out float halfSize))
                        {
                            args.Context.AddString(usage);
                            return;
                        }

                        centerX = cx;
                        centerZ = cz;
                        half = halfSize;
                        continue;
                    }

                    if (positional == 0)
                    {
                        if (!int.TryParse(arg, out step))
                        {
                            args.Context.AddString(usage);
                            return;
                        }

                        positional++;
                        continue;
                    }

                    if (positional == 1)
                    {
                        dir = arg;
                        positional++;
                        continue;
                    }

                    args.Context.AddString(usage);
                    return;
                }

                WorldDump(step, dir, args.Context.AddString, centerX, centerZ, half);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_zone_ready", "Report whether every zone within a radius of a point is loaded, for scripts that poll after a teleport instead of sleeping: cli_zone_ready <x> <z> [radius=32]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 3 || !float.TryParse(args[1], out float x) || !float.TryParse(args[2], out float z))
                {
                    args.Context.AddString("Usage: cli_zone_ready <x> <z> [radius=32]");
                    return;
                }

                float radius = 32f;
                if (args.Length >= 4)
                {
                    float.TryParse(args[3], out radius);
                }

                ZoneReady(x, z, Mathf.Clamp(radius, 1f, 200f), args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_clear_view", "Capture helper: remove trees, logs, rocks and other destructible clutter around a point, leaving pieces, characters, items and locations: cli_clear_view <x> <z> [radius=40]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 3 || !float.TryParse(args[1], out float x) || !float.TryParse(args[2], out float z))
                {
                    args.Context.AddString("Usage: cli_clear_view <x> <z> [radius=40]");
                    return;
                }

                float radius = 40f;
                if (args.Length >= 4)
                {
                    float.TryParse(args[3], out radius);
                }

                AsyncCommands.StartClearView(x, z, Mathf.Clamp(radius, 1f, 120f), args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_mist", "Capture helper: switch the loaded Mistlands mist volumes off, or every switched-off volume back on: cli_mist <off|on>. Volumes in zones loaded later need the command again", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2 || (!args[1].Equals("on", StringComparison.OrdinalIgnoreCase) && !args[1].Equals("off", StringComparison.OrdinalIgnoreCase)))
                {
                    args.Context.AddString("Usage: cli_mist <off|on>");
                    return;
                }

                bool on = args[1].Equals("on", StringComparison.OrdinalIgnoreCase);
                // The Mister component only, never a GameObject or an inactive object (#19). "on" re-enables every
                // switched-off volume on an active object, whichever command switched it off.
                int changed = on
                    ? MistVolumes.On(UnityEngine.Object.FindObjectsByType<Mister>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    : MistVolumes.Off().Count;

                args.Context.AddString($"OK: MIST volumes={changed} state={(on ? "on" : "off")}");
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_piece_health", "List building pieces near the local player with stored health, full health and the active damage visual: cli_piece_health [radius=30] [nameFilter]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                float radius = 30f;
                if (args.Length >= 2)
                {
                    float.TryParse(args[1], out radius);
                }

                string? filter = args.Length >= 3 ? args[2] : null;
                PieceHealth(Mathf.Clamp(radius, 1f, 200f), filter, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_piece_set_health", "Set building pieces near the local player to a percentage of full health and refresh their damage visuals: cli_piece_set_health <pct> [radius=30] [nameFilter]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2 || !float.TryParse(args[1], out float pct))
                {
                    args.Context.AddString("Usage: cli_piece_set_health <pct> [radius=30] [nameFilter]");
                    return;
                }

                float radius = 30f;
                if (args.Length >= 3)
                {
                    float.TryParse(args[2], out radius);
                }

                string? filter = args.Length >= 4 ? args[3] : null;
                PieceSetHealth(Mathf.Clamp(pct, 0.1f, 100f), Mathf.Clamp(radius, 1f, 200f), filter, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_weapon_state", "Print equipped weapon, ammo, and reload state", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                PrintWeaponState(args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_set_tutorials", "Enable or disable Hugin tutorial ravens: cli_set_tutorials <true|false>", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2 || !bool.TryParse(args[1], out bool enabled))
                {
                    args.Context.AddString("Usage: cli_set_tutorials <true|false>");
                    return;
                }

                Raven.m_tutorialsEnabled = enabled;
                bool dismissed = false;
                if (!enabled && Raven.m_instance != null && Raven.m_instance.IsSpawned())
                {
                    Raven.m_instance.FlyAway(forceTeleport: true);
                    dismissed = true;
                }

                args.Context.AddString($"OK: tutorialsEnabled={enabled} dismissedActiveRaven={dismissed}");
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_set_player_safety", "Set local player god, ghost and debug modes (true also turns cheats on; true targetable leaves ghost off) and report each: cli_set_player_safety <true|false> [targetable]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (!PlayerModes.TryParseSafety(args.Args, out bool enabled, out bool targetable, out string error))
                {
                    args.Context.AddString(error);
                    return;
                }

                SetPlayerSafety(enabled, args.Context.AddString, targetable);
            }, isCheat: true);

            // Vanilla confirmcheats is a remote server command when this client joined a dedicated server: its
            // success reply does not mark the local PlayerProfile, so the next local cheat-classified command is
            // still refused. This explicit local equivalent is for disposable test characters only.
            new Terminal.ConsoleCommand("cli_acknowledge_local_cheats", "Permanently mark the current local character as having used cheats (disposable test characters only): cli_acknowledge_local_cheats", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length != 1)
                {
                    args.Context.AddString("Usage: cli_acknowledge_local_cheats");
                    return;
                }
                if (Player.m_localPlayer == null || Game.instance == null)
                {
                    args.Context.AddString("ERROR: code=no_local_player A loaded local character is required");
                    return;
                }
                PlayerProfile profile = Game.instance.GetPlayerProfile();
                if (!profile.m_usedCheats)
                {
                    profile.m_usedCheats = true;
                    profile.IncrementStat(PlayerStatType.Cheats);
                }
                args.Context.AddString("OK: localCharacterCheated=" + profile.m_usedCheats);
            }, isCheat: false);

            new Terminal.ConsoleCommand("cli_fly", "Report, set or toggle the local player's debug fly without the Z key, which needs cheats in effect and so never works on a client joined to a dedicated server: cli_fly [on|off|toggle]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                Player player = Player.m_localPlayer;
                if (player == null)
                {
                    args.Context.AddString("ERROR: No local player found");
                    return;
                }

                bool current = player.InDebugFlyMode();
                if (!PlayerModes.TryFlyTarget(args.Args, current, out bool target, out _, out string error))
                {
                    args.Context.AddString(error);
                    return;
                }

                // ToggleDebugFly flips the flag, so it is called only when the state differs.
                if (target != current)
                {
                    player.ToggleDebugFly();
                }
                bool fly = player.InDebugFlyMode();
                args.Context.AddString(PlayerModes.FlyLine(fly, fly != current));
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_give_item", "Add an item directly to the local player inventory: cli_give_item <prefab> [count] [quality]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_give_item <prefab> [count] [quality]");
                    return;
                }

                int count = 1;
                if (args.Length >= 3)
                {
                    int.TryParse(args[2], out count);
                }

                int quality = 1;
                if (args.Length >= 4)
                {
                    int.TryParse(args[3], out quality);
                }

                GiveItem(args[1], Math.Max(1, count), Mathf.Clamp(quality, 1, 4), args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_equip_item", "Equip an item from the local player inventory: cli_equip_item <prefab-or-display-name>", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_equip_item <prefab-or-display-name>");
                    return;
                }

                EquipInventoryItem(args[1], args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_apply_magic_effect", "Apply a single Epic Loot effect to an inventory item: cli_apply_magic_effect <item> <effect> [rarity] [value]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 3)
                {
                    args.Context.AddString("Usage: cli_apply_magic_effect <item> <effect> [rarity] [value]");
                    return;
                }

                string rarity = args.Length >= 4 ? args[3] : "Magic";
                float value = 1f;
                if (args.Length >= 5)
                {
                    float.TryParse(args[4], out value);
                }

                ApplyMagicEffect(args[1], args[2], rarity, value, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_setup_reload_on_kill_clip", "Prepare inventory for ReloadOnKill capture: cli_setup_reload_on_kill_clip [crossbow] [bolt] [boltCount]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                string crossbow = args.Length >= 2 ? args[1] : "CrossbowArbalest";
                string bolt = args.Length >= 3 ? args[2] : "BoltCarapace";
                int boltCount = 100;
                if (args.Length >= 4)
                {
                    int.TryParse(args[3], out boltCount);
                }

                SetupReloadOnKillClip(crossbow, bolt, Math.Max(1, boltCount), args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_zdo_resend_destroyed", "Destroy a local ZDO, then resend it through ZDOData: cli_zdo_resend_destroyed <zdoId> [delaySeconds]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_zdo_resend_destroyed <zdoId> [delaySeconds]");
                    return;
                }

                float delaySeconds = 3f;
                if (args.Length >= 3)
                {
                    float.TryParse(args[2], out delaySeconds);
                }

                ResendDestroyedZdo(args[1], Math.Max(0.5f, delaySeconds), args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_send_chat_rpc", "Send a routed chat RPC to the server: cli_send_chat_rpc <message>", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_send_chat_rpc <message>");
                    return;
                }

                SendChatRpc(string.Join(" ", Enumerable.Range(1, args.Length - 1).Select(i => args[i])), args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_damage_nearest_character", "Damage the nearest non-player character by prefab/name: cli_damage_nearest_character <name> [damage] [radius]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_damage_nearest_character <name> [damage] [radius]");
                    return;
                }

                float damage = 15f;
                if (args.Length >= 3)
                {
                    float.TryParse(args[2], out damage);
                }

                float radius = 80f;
                if (args.Length >= 4)
                {
                    float.TryParse(args[3], out radius);
                }

                DamageNearestCharacter(args[1], damage, radius, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_rpc_damage_nearest_character", "Send RPC_Damage to the nearest non-player character: cli_rpc_damage_nearest_character <name> [damage] [radius]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_rpc_damage_nearest_character <name> [damage] [radius]");
                    return;
                }

                float damage = 15f;
                if (args.Length >= 3)
                {
                    float.TryParse(args[2], out damage);
                }

                float radius = 80f;
                if (args.Length >= 4)
                {
                    float.TryParse(args[3], out radius);
                }

                SendDamageRpcToNearestCharacter(args[1], damage, radius, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_rpc_damage_burst_nearest_character", "Send repeated RPC_Damage messages and report client send timing: cli_rpc_damage_burst_nearest_character <name> [damage] [radius] [count]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_rpc_damage_burst_nearest_character <name> [damage] [radius] [count]");
                    return;
                }

                float damage = 1f;
                if (args.Length >= 3)
                {
                    float.TryParse(args[2], out damage);
                }

                float radius = 80f;
                if (args.Length >= 4)
                {
                    float.TryParse(args[3], out radius);
                }

                int count = 20;
                if (args.Length >= 5)
                {
                    int.TryParse(args[4], out count);
                }

                SendDamageRpcBurstToNearestCharacter(args[1], damage, radius, count, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_rpc_use_nearest", "Send a routed interaction RPC to the nearest object: cli_rpc_use_nearest <door|container|pickable> <name> [radius]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 3)
                {
                    args.Context.AddString("Usage: cli_rpc_use_nearest <door|container|pickable> <name> [radius]");
                    return;
                }

                float radius = 30f;
                if (args.Length >= 4)
                {
                    float.TryParse(args[3], out radius);
                }

                SendInteractionRpcToNearest(args[1], args[2], radius, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_set_guardian_power", "Set the current guardian power: cli_set_guardian_power <power>", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_set_guardian_power <power>");
                    return;
                }

                SetGuardianPower(args[1], args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_set_deathlink_choice", "Set the Deathlink choice: cli_set_deathlink_choice <choice>", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_set_deathlink_choice <choice>");
                    return;
                }

                SetDeathlinkChoice(args[1], args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_walk", "Walk forward for a duration: cli_walk <seconds> [run]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2 || !float.TryParse(args[1], out float seconds))
                {
                    args.Context.AddString("Usage: cli_walk <seconds> [run]");
                    return;
                }

                bool run = args.Length >= 3 && args[2].Equals("run", StringComparison.OrdinalIgnoreCase);
                Walk(seconds, run, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_player_state", "Print current player state", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                PrintPlayerState(args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_open_map", "Open the large map", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                OpenMap(args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_map_zoom", "Set large map zoom: cli_map_zoom <0.01-1>", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2 || !float.TryParse(args[1], out float zoom))
                {
                    args.Context.AddString("Usage: cli_map_zoom <0.01-1>");
                    return;
                }

                SetMapZoom(zoom, args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_map_center", "Center large map on world coordinates: cli_map_center <x> <z>", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 3 || !float.TryParse(args[1], out float x) || !float.TryParse(args[2], out float z))
                {
                    args.Context.AddString("Usage: cli_map_center <x> <z>");
                    return;
                }

                CenterMap(x, z, args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_explore_map", "Reveal the full local minimap", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                ExploreMap(args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_bc_screenshot", "Save a Better Continents minimap screenshot: cli_bc_screenshot [resolution] [path]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                int resolution = 2048;
                if (args.Length >= 2 && !int.TryParse(args[1], out resolution))
                {
                    args.Context.AddString("Usage: cli_bc_screenshot [resolution] [path]");
                    return;
                }

                string? path = args.Length >= 3 ? args[2] : null;
                SaveBetterContinentsScreenshot(Math.Max(256, resolution), path, args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_biome_map", "Export generated biome colors: cli_biome_map [resolution] [path] [radius]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                int resolution = 4096;
                if (args.Length >= 2 && !int.TryParse(args[1], out resolution))
                {
                    args.Context.AddString("Usage: cli_biome_map [resolution] [path] [radius]");
                    return;
                }

                string? path = args.Length >= 3 ? args[2] : null;
                float radius = 10000f;
                if (args.Length >= 4 && !float.TryParse(args[3], out radius))
                {
                    args.Context.AddString("Usage: cli_biome_map [resolution] [path] [radius]");
                    return;
                }

                SaveBiomeMap(Mathf.Clamp(resolution, 256, 8192), path, Mathf.Clamp(radius, 1000f, 12000f), args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_set_tod", "Set local debug time of day: cli_set_tod <0-1|-1>", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2 || !float.TryParse(args[1], out float dayFraction))
                {
                    args.Context.AddString("Usage: cli_set_tod <0-1|-1>");
                    return;
                }

                SetDebugTimeOfDay(dayFraction, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_set_env", "Set local debug environment: cli_set_env <env|reset>", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_set_env <env|reset>");
                    return;
                }

                SetDebugEnvironment(args[1], args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_sleep_state", "Print local player bed flag and world sleep timing state", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                PrintSleepState(args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_set_in_bed", "Set local player ZDO inBed flag for validation: cli_set_in_bed <true|false>", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2 || !bool.TryParse(args[1], out bool inBed))
                {
                    args.Context.AddString("Usage: cli_set_in_bed <true|false>");
                    return;
                }

                SetInBedFlag(inBed, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_bed_say", "Attach as if in bed and say a chat message: cli_bed_say <message> [direct]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_bed_say <message> [direct]");
                    return;
                }

                bool direct = args.Length >= 3 && args[args.Length - 1].Equals("direct", StringComparison.OrdinalIgnoreCase);
                int messageArgCount = direct ? args.Length - 2 : args.Length - 1;
                string message = string.Join(" ", Enumerable.Range(1, messageArgCount).Select(i => args[i]));
                AttachBedAndSay(message, direct, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_forged_say_zdo", "Send a Say RPC against a specific ZDO: cli_forged_say_zdo <userId:id> <message>", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 3 || !TryParseZdoId(args[1], out ZDOID targetZdo))
                {
                    args.Context.AddString("Usage: cli_forged_say_zdo <userId:id> <message>");
                    return;
                }

                string message = string.Join(" ", Enumerable.Range(2, args.Length - 2).Select(i => args[i]));
                SendForgedSayToZdo(targetZdo, message, args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_clear_inventory", "Clear the local player's inventory for validation tests", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                ClearLocalInventory(args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_check_bird_drop", "Check for the carried/drop/death repro signal after normal landing", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                CheckBirdDropSignal(args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_close_store", "Close the store/trader UI", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (StoreGui.IsVisible())
                {
                    StoreGui.instance.Hide();
                    args.Context.AddString("OK: Store closed");
                }
                else
                {
                    args.Context.AddString("OK: Store was not open");
                }
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_check_global_key", "Check a ZoneSystem global key: cli_check_global_key <key>", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_check_global_key <key>");
                    return;
                }

                CheckGlobalKey(args[1], args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_store_items", "Print the currently visible trader store items", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                PrintVisibleStoreItems(args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_trader_items_nearest", "Print available items for the nearest trader: cli_trader_items_nearest [radius] [name]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                float radius = 30f;
                if (args.Length >= 2)
                {
                    float.TryParse(args[1], out radius);
                }

                string requestedName = args.Length >= 3 ? args[2] : "";
                PrintNearestTraderItems(radius, requestedName, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_interact_nearest_trader", "Interact with the nearest trader: cli_interact_nearest_trader [radius] [name]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                float radius = 30f;
                if (args.Length >= 2)
                {
                    float.TryParse(args[1], out radius);
                }

                string requestedName = args.Length >= 3 ? args[2] : "";
                InteractNearestTrader(radius, requestedName, args.Context.AddString);
            }, isCheat: true);

            new Terminal.ConsoleCommand("cli_connect", "Queue a server join: cli_connect <host:port> [password]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_connect <host:port> [password]");
                    return;
                }

                if (FejdStartup.instance == null)
                {
                    args.Context.AddString("ERROR: Main menu is not available");
                    return;
                }

                if (ZSteamMatchmaking.instance == null)
                {
                    args.Context.AddString("ERROR: Steam matchmaking is not available");
                    return;
                }

                string address = args[1];
                if (args.Length >= 3)
                {
                    SetServerPassword(args[2]);
                }

                StandardSession.RequestAutoStartQueuedJoin();
                ZSteamMatchmaking.instance.QueueServerJoin(address);
                args.Context.AddString($"OK: Queued server join for {address}");
            });

            new Terminal.ConsoleCommand("cli_connect_direct", "Join a dedicated server directly: cli_connect_direct <host[:port]> [password]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_connect_direct <host[:port]> [password]");
                    return;
                }

                string address = args[1];
                if (!TryParseHostPort(address, out string host, out int port))
                {
                    args.Context.AddString($"ERROR: Invalid server address '{address}'");
                    return;
                }

                if (args.Length >= 3)
                {
                    SetServerPassword(args[2]);
                }

                StartDedicatedServerJoin(host, port, args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_connect_steam_user", "Join a hosted Steam game: cli_connect_steam_user <steamId> [password]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2 || !ulong.TryParse(args[1], out ulong steamId))
                {
                    args.Context.AddString("Usage: cli_connect_steam_user <steamId> [password]");
                    return;
                }

                StartSteamUserJoin(steamId, args.Length >= 3 ? args[2] : null, args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_connect_playfab_user", "Join a hosted PlayFab game: cli_connect_playfab_user <remotePlayerId> [password]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2 || string.IsNullOrWhiteSpace(args[1]))
                {
                    args.Context.AddString("Usage: cli_connect_playfab_user <remotePlayerId> [password]");
                    return;
                }

                StartPlayFabUserJoin(args[1], args.Length >= 3 ? args[2] : null, args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_connection_status", "Print the current Valheim network connection status", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                PrintConnectionStatus(args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_create_world", "Create a local world with a KNOWN seed, so a terrain report can be reproduced: cli_create_world <worldName> <seed> [--overwrite]. Writes the world metadata and stops; start it with cli_start_local_world. Runs at the main menu, like the other world commands, so it is not cheat-gated", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 3)
                {
                    args.Context.AddString("Usage: cli_create_world <worldName> <seed> [--overwrite]");
                    return;
                }

                bool overwrite = false;
                for (int i = 3; i < args.Length; i++)
                {
                    if (args[i].Equals("--overwrite", StringComparison.OrdinalIgnoreCase) && !overwrite)
                    {
                        overwrite = true;
                    }
                    else
                    {
                        args.Context.AddString("Usage: cli_create_world <worldName> <seed> [--overwrite]");
                        return;
                    }
                }

                CreateWorldWithSeed(args[1], args[2], overwrite, args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_start_local_world", "Create/select and start a local world: cli_start_local_world <worldName>", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 2)
                {
                    args.Context.AddString("Usage: cli_start_local_world <worldName>");
                    return;
                }

                StartLocalWorld(args[1], args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_start_host_world", "Create/select and host a local world: cli_start_host_world <worldName> [--password <password>] [--public true|false] [--crossplay true|false]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                string[] parts = new string[args.Length];
                for (int i = 0; i < args.Length; i++)
                {
                    parts[i] = args[i];
                }

                if (!TryParseHostedWorldOptions(parts, 1, out string worldName, out bool publicServer, out bool crossplay, out string? password, out string error))
                {
                    args.Context.AddString(error);
                    return;
                }

                StartHostedWorld(worldName, publicServer, crossplay, password, args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_multiplayer_identity", "Print Steam/PlayFab multiplayer identity and host state", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                PrintMultiplayerIdentity(args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_check_intro_complete", "Check that the first-spawn Valkyrie intro state is cleared", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                CheckIntroComplete(args.Context.AddString);
            });

            new Terminal.ConsoleCommand("cli_logout_save", "Log out through Valheim's normal save path", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                LogoutSave(args.Context.AddString);
            });

            valheimCLIPlugin.Log.LogInfo("Custom CLI commands registered");
        }

        public static void TeleportPlayer(Vector3 position, Action<string> addOutput, bool distant = true)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            TeleportAnswer answer = RequestTeleport(player, position, distant);
            if (answer != TeleportAnswer.Accepted)
            {
                addOutput($"ERROR: code=teleport_refused reason={PlayerModes.DescribeRefusal(answer)} {TeleportStateFields(player)}");
                return;
            }
            addOutput($"OK: Teleported to {position.x:F1}, {position.y:F1}, {position.z:F1} distant={distant}");
        }

        /// <summary>
        /// Ask the game to teleport the local player and say what it answered.
        /// Player.TeleportTo returns false, and does nothing, while a teleport
        /// is running and for 2 s after one finishes; the return value is the
        /// only sign of that.
        /// </summary>
        public static TeleportAnswer RequestTeleport(Player player, Vector3 position, bool distant)
        {
            return PlayerModes.RequestTeleport(TeleportBlocker(player),
                () => player.TeleportTo(position, player.transform.rotation, distantTeleport: distant),
                () => player.m_nview != null && player.m_nview.IsOwner(),
                player.IsTeleporting);
        }

        /// <summary>
        /// What would undo a teleport right now. TeleportTo itself accepts in
        /// these states: during the first-spawn intro the valkyrie sets the
        /// player's position every frame until it drops them, and an
        /// attachment (seat, bed, helm, saddle) does the same from its attach
        /// point.
        /// </summary>
        public static TeleportBlock TeleportBlocker(Player player)
        {
            return PlayerModes.Blocker(player.InIntro(), ValkyrieCarriesPlayer(), player.IsAttached(), player.IsDead());
        }

        private static bool ValkyrieCarriesPlayer()
        {
            Valkyrie valkyrie = Valkyrie.m_instance;
            return valkyrie != null && valkyrie.enabled && !valkyrie.m_droppedPlayer;
        }

        /// <summary>The player-state fields a refused or failed teleport reports, named as cli_player_state names them.</summary>
        public static string TeleportStateFields(Player player)
        {
            Vector3 p = player.transform.position;
            return string.Format(CultureInfo.InvariantCulture,
                "inIntro={0} valkyrieCarrying={1} attached={2} dead={3} teleporting={4} position={5:F1},{6:F1},{7:F1}",
                player.InIntro(), ValkyrieCarriesPlayer(), player.IsAttached(), player.IsDead(), player.IsTeleporting(), p.x, p.y, p.z);
        }

        public static void GotoLocation(string locationNameOrGroup, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            ZoneSystem zoneSystem = ZoneSystem.instance;
            if (zoneSystem == null)
            {
                addOutput("ERROR: ZoneSystem not available");
                return;
            }

            Dictionary<Vector2s, ZoneSystem.LocationInstance> locationInstances = zoneSystem.m_locationInstances;
            if (locationInstances == null)
            {
                addOutput("ERROR: Location instances not available");
                return;
            }

            ZoneSystem.LocationInstance? nearest = null;
            float nearestDistance = float.MaxValue;
            foreach (KeyValuePair<Vector2s, ZoneSystem.LocationInstance> kvp in locationInstances)
            {
                ZoneSystem.LocationInstance locationInstance = kvp.Value;
                if (locationInstance.m_location == null)
                {
                    continue;
                }

                bool prefabMatches = locationInstance.m_location.m_prefabName.Equals(locationNameOrGroup, StringComparison.OrdinalIgnoreCase);
                bool groupMatches = locationInstance.m_location.m_group.Equals(locationNameOrGroup, StringComparison.OrdinalIgnoreCase);
                if (!prefabMatches && !groupMatches)
                {
                    continue;
                }

                float distance = Vector3.Distance(player.transform.position, locationInstance.m_position);
                if (distance < nearestDistance)
                {
                    nearestDistance = distance;
                    nearest = locationInstance;
                }
            }

            if (nearest == null)
            {
                addOutput($"ERROR: Location or group '{locationNameOrGroup}' not found");
                return;
            }

            ZoneSystem.LocationInstance target = nearest.Value;
            Vector3 targetPosition = target.m_position;
            player.TeleportTo(targetPosition, player.transform.rotation, distantTeleport: true);
            addOutput($"OK: Teleported to {target.m_location.m_prefabName} group={target.m_location.m_group} at {targetPosition.x:F0}, {targetPosition.y:F0}, {targetPosition.z:F0} placed={target.m_placed} distance={nearestDistance:F0}");
        }

        public static void FindLocations(string query, int limit, Action<string> addOutput)
        {
            ZoneSystem zoneSystem = ZoneSystem.instance;
            if (zoneSystem == null)
            {
                addOutput("ERROR: ZoneSystem not available");
                return;
            }

            Dictionary<Vector2s, ZoneSystem.LocationInstance> locationInstances = zoneSystem.m_locationInstances;
            if (locationInstances == null)
            {
                addOutput("ERROR: Location instances not available");
                return;
            }

            string normalizedQuery = query.Trim();
            Vector3 playerPosition = Player.m_localPlayer != null ? Player.m_localPlayer.transform.position : Vector3.zero;
            List<ZoneSystem.LocationInstance> matches = new();
            foreach (KeyValuePair<Vector2s, ZoneSystem.LocationInstance> kvp in locationInstances)
            {
                ZoneSystem.LocationInstance locationInstance = kvp.Value;
                if (locationInstance.m_location == null)
                {
                    continue;
                }

                string prefabName = locationInstance.m_location.m_prefabName ?? "";
                string groupName = locationInstance.m_location.m_group ?? "";
                if (prefabName.IndexOf(normalizedQuery, StringComparison.OrdinalIgnoreCase) < 0 &&
                    groupName.IndexOf(normalizedQuery, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                matches.Add(locationInstance);
            }

            matches.Sort((a, b) => Vector3.Distance(playerPosition, a.m_position).CompareTo(Vector3.Distance(playerPosition, b.m_position)));
            int emitted = 0;
            foreach (ZoneSystem.LocationInstance locationInstance in matches)
            {
                if (emitted >= limit)
                {
                    break;
                }

                Vector3 position = locationInstance.m_position;
                float distance = Vector3.Distance(playerPosition, position);
                addOutput($"LOCATION prefab={locationInstance.m_location.m_prefabName} group={locationInstance.m_location.m_group} pos=({position.x:F0},{position.y:F0},{position.z:F0}) placed={locationInstance.m_placed} distance={distance:F0}");
                emitted++;
            }

            addOutput($"OK: FIND_LOCATIONS query='{query}' matched={matches.Count} shown={emitted}");
        }

        public static void CreateCharacter(string characterName, bool replace, bool forceLocal, bool skipIntro, Action<string> addOutput)
        {
            if (characterName.Length < 3)
            {
                addOutput("ERROR: Character name must be at least 3 characters");
                return;
            }

            if (characterName.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
            {
                addOutput("ERROR: Character name contains invalid filename characters");
                return;
            }

            FejdStartup fejd = FejdStartup.instance;
            if (fejd == null)
            {
                addOutput("ERROR: Main menu is not available");
                return;
            }

            string filename = characterName.ToLowerInvariant();
            FileHelpers.FileSource fileSource = forceLocal ? FileHelpers.FileSource.Local : FileHelpers.FileSource.Auto;
            bool exists = PlayerProfile.HaveProfile(filename);
            if (exists)
            {
                if (!replace)
                {
                    addOutput($"ERROR: Character '{characterName}' already exists. Use --replace to recreate it.");
                    return;
                }
            }

            // The selected character is also the menu's preview player. Vanilla
            // resets that preview in OnCharacterNew before saving a new profile;
            // reusing it copies the selected character's inventory and mod data.
            fejd.OnCharacterNew();
            Player? previewPlayer = fejd.GetPreviewPlayer();
            if (previewPlayer == null)
            {
                fejd.OnNewCharacterCancel();
                addOutput("ERROR: Fresh character preview player is not available");
                return;
            }

            PlayerProfile profile;
            try
            {
                if (exists && replace)
                {
                    PlayerProfile.RemoveProfile(filename);
                    SaveSystem.InvalidateCache();
                }

                profile = new PlayerProfile(filename, fileSource);
                if (forceLocal)
                {
                    profile.m_fileSource = FileHelpers.FileSource.Local;
                }

                // A new profile is marked for the first-spawn intro: the game
                // queues it when the world starts and spawns the player on a
                // valkyrie that holds it (and refuses teleports) until someone
                // dismisses the text. Saved as already spawned once, the character
                // lands at the start like a returning one; the game clears this
                // flag itself after the first spawn.
                if (skipIntro)
                {
                    profile.m_firstSpawn = false;
                }

                previewPlayer.GiveDefaultItems();
                profile.SetName(characterName);
                profile.SavePlayerData(previewPlayer);
                if (!profile.Save())
                {
                    addOutput($"ERROR: Failed to save character '{characterName}'");
                    return;
                }

                SaveSystem.InvalidateCache();
            }
            finally
            {
                fejd.OnNewCharacterCancel();
            }

            ProfilesField?.SetValue(fejd, null);
            SetSelectedProfileMethod?.Invoke(fejd, new object[] { filename });
            PlatformPrefs.SetString("profile", filename);
            Game.SetProfile(filename, profile.m_fileSource);

            addOutput($"OK: Created and selected character '{characterName}' ({profile.m_fileSource}) intro={(profile.m_firstSpawn ? "on" : "skipped")}");
        }

        public static void SelectCharacter(string characterNameOrFilename, Action<string> addOutput)
        {
            if (characterNameOrFilename.Length < 3)
            {
                addOutput("ERROR: Character name must be at least 3 characters");
                return;
            }

            FejdStartup fejd = FejdStartup.instance;
            if (fejd == null)
            {
                addOutput("ERROR: Main menu is not available");
                return;
            }

            SaveSystem.InvalidateCache();
            List<PlayerProfile> profiles = SaveSystem.GetAllPlayerProfiles();
            if (profiles.Count == 0)
            {
                addOutput("ERROR: No local character profile is available");
                return;
            }

            string requested = characterNameOrFilename.Trim();
            string requestedFilename = requested.ToLowerInvariant();
            PlayerProfile? profile = profiles.FirstOrDefault(candidate =>
                candidate.GetFilename().Equals(requestedFilename, StringComparison.OrdinalIgnoreCase) ||
                candidate.GetName().Equals(requested, StringComparison.OrdinalIgnoreCase));

            if (profile == null)
            {
                addOutput($"ERROR: Character '{characterNameOrFilename}' was not found");
                return;
            }

            ProfilesField?.SetValue(fejd, profiles);
            SetSelectedProfileMethod?.Invoke(fejd, new object[] { profile.GetFilename() });
            PlatformPrefs.SetString("profile", profile.GetFilename());
            Game.SetProfile(profile.GetFilename(), profile.m_fileSource);

            addOutput($"OK: Selected character '{profile.GetName()}' ({profile.GetFilename()}, {profile.m_fileSource})");
        }

        public static void SpawnNear(string prefabName, int count, int level, float radius, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            ZNetScene znetScene = ZNetScene.instance;
            if (znetScene == null)
            {
                addOutput("ERROR: ZNetScene not available");
                return;
            }

            string resolvedName = ResolvePrefabName(prefabName, znetScene);
            GameObject prefab = znetScene.GetPrefab(resolvedName);
            if (prefab == null)
            {
                addOutput($"ERROR: Prefab '{prefabName}' not found");
                return;
            }

            count = Mathf.Clamp(count, 1, 20);
            level = Mathf.Clamp(level, 1, 10);
            radius = Mathf.Clamp(radius, 0.5f, 50f);

            Vector3 basePosition = player.transform.position + player.transform.forward * radius + Vector3.up;
            SpawnPrefabAt(prefab, resolvedName, basePosition, count, level, radius, "near player", addOutput);
        }

        public static void SpawnAt(string prefabName, float x, float y, float z, int count, int level, float radius, Action<string> addOutput)
        {
            ZNetScene znetScene = ZNetScene.instance;
            if (znetScene == null)
            {
                addOutput("ERROR: ZNetScene not available");
                return;
            }

            string resolvedName = ResolvePrefabName(prefabName, znetScene);
            GameObject prefab = znetScene.GetPrefab(resolvedName);
            if (prefab == null)
            {
                addOutput($"ERROR: Prefab '{prefabName}' not found");
                return;
            }

            count = Mathf.Clamp(count, 1, 20);
            level = Mathf.Clamp(level, 1, 10);
            radius = Mathf.Clamp(radius, 0.5f, 50f);

            SpawnPrefabAt(prefab, resolvedName, new Vector3(x, y, z), count, level, radius, "at", addOutput);
        }

        public static void SpawnFrozenNear(string prefabName, int count, int level, float distance, float spacing, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            ZNetScene znetScene = ZNetScene.instance;
            if (znetScene == null)
            {
                addOutput("ERROR: ZNetScene not available");
                return;
            }

            string resolvedName = ResolvePrefabName(prefabName, znetScene);
            GameObject prefab = znetScene.GetPrefab(resolvedName);
            if (prefab == null)
            {
                addOutput($"ERROR: Prefab '{prefabName}' not found");
                return;
            }

            if (prefab.GetComponent<Character>() == null)
            {
                addOutput($"ERROR: Prefab '{resolvedName}' is not a character");
                return;
            }

            count = Mathf.Clamp(count, 1, 20);
            level = Mathf.Clamp(level, 1, 10);
            distance = Mathf.Clamp(distance, 1f, 80f);
            spacing = Mathf.Clamp(spacing, 0.5f, 20f);

            Vector3 forward = player.transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.001f)
            {
                forward = Vector3.forward;
            }
            forward.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
            Vector3 center = player.transform.position + forward * distance;
            Quaternion rotation = Quaternion.LookRotation(-forward, Vector3.up);

            List<string> zdoIds = new();
            for (int i = 0; i < count; i++)
            {
                float offset = (i - (count - 1) * 0.5f) * spacing;
                Vector3 position = center + right * offset;
                if (ZoneSystem.instance != null && ZoneSystem.instance.GetGroundHeight(position, out float groundY))
                {
                    position.y = groundY;
                }
                GameObject spawned = UnityEngine.Object.Instantiate(prefab, position, rotation);
                Character character = spawned.GetComponent<Character>();
                if (character == null)
                {
                    UnityEngine.Object.Destroy(spawned);
                    continue;
                }

                if (level > 1)
                {
                    character.SetLevel(level);
                }

                FreezeCharacter(spawned, position, rotation);
                ZNetView nview = spawned.GetComponent<ZNetView>();
                if (nview != null && nview.IsValid())
                {
                    zdoIds.Add(nview.GetZDO().m_uid.ToString());
                }
            }

            string zdoText = zdoIds.Count > 0 ? string.Join(",", zdoIds) : "none";
            addOutput($"OK: Spawned frozen {count}x {resolvedName} distance={distance:F1} spacing={spacing:F1}; zdo={zdoText}");
        }

        public static void ListNearbyPrefabs(float radius, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            radius = Mathf.Clamp(radius, 0.5f, 30f);
            ListPrefabsAt(player.transform.position, radius, addOutput);
        }

        /// <summary>
        /// Position-anchored census. Unlike ListNearbyPrefabs it is immune to
        /// the player moving mid-measurement; the anchor must still be within
        /// the player's loaded range.
        /// </summary>
        public static void ListPrefabsAt(Vector3 playerPos, float radius, Action<string> addOutput)
        {
            Collider[] colliders = Physics.OverlapSphere(playerPos, radius);
            Dictionary<GameObject, float> found = new();
            Dictionary<GameObject, ZNetView> views = new();
            foreach (Collider collider in colliders)
            {
                if (collider.GetComponentInParent<Player>() != null)
                    continue;
                if (collider.GetComponentInParent<Heightmap>() != null)
                    continue;

                ZNetView nview = collider.GetComponentInParent<ZNetView>();
                GameObject root = nview != null ? nview.gameObject : collider.gameObject;
                float distance = Vector3.Distance(playerPos, collider.ClosestPoint(playerPos));
                if (!found.TryGetValue(root, out float existing) || distance < existing)
                {
                    found[root] = distance;
                }

                if (nview != null && !views.ContainsKey(root))
                {
                    views[root] = nview;
                }
            }

            foreach (KeyValuePair<GameObject, float> entry in found.OrderBy(item => item.Value))
            {
                Vector3 pos = entry.Key.transform.position;
                // Positions to the millimetre, not the decimetre. At F1 the
                // rounding error is 5 cm per axis, which on a crossing at 45
                // degrees projects to 7 cm along it -- enough to make pieces on
                // an exact 2 m grid look 6 cm off it. The census is used to
                // check geometry, so it has to be finer than what it measures.
                // Rotation as well as position: a piece can be exactly where
                // it belongs and still be one no player could place, because
                // the vanilla hammer builds every ghost at Euler(0, yaw, 0)
                // with yaw a multiple of Player.m_placeRotationDegrees. Euler
                // angles come back in [0,360); pitch and roll are reported
                // signed about zero, which is how "level" reads.
                Vector3 euler = entry.Key.transform.rotation.eulerAngles;
                float pitch = Mathf.DeltaAngle(0f, euler.x);
                float roll = Mathf.DeltaAngle(0f, euler.z);
                addOutput(FormattableString.Invariant($"PREFAB name={CleanPrefabName(entry.Key.name)} distance={entry.Value:F2} pos={pos.x:F3},{pos.y:F3},{pos.z:F3} rot={pitch:F3},{euler.y:F3},{roll:F3} {DescribeNetIdentity(entry.Key, views)}"));
            }

            addOutput(FormattableString.Invariant($"OK: NEARBY_PREFABS radius={radius:F1} count={found.Count}"));
        }

        /// <summary>
        /// The networked identity of a listed object, so two clients can be
        /// compared by WHICH pieces they see rather than by how many.
        ///
        /// zdo is ZDOID.ToString() = "userID:id". The userID half is the
        /// SESSION id of whoever created the object, so a ZDOID is only
        /// comparable within one server session: after a server restart the
        /// same piece comes back under a different id and must be matched on
        /// name+position instead. owner is the peer currently simulating it,
        /// and 0 means nobody claims it.
        ///
        /// An object with no ZNetView is purely local (client-side scenery),
        /// which is itself worth seeing in a two-client comparison, so it is
        /// reported as zdo=local rather than dropped.
        /// </summary>
        private static string DescribeNetIdentity(GameObject root, Dictionary<GameObject, ZNetView> views)
        {
            if (!views.TryGetValue(root, out ZNetView nview) || nview == null)
            {
                return "zdo=local owner=none";
            }

            if (!nview.IsValid())
            {
                return "zdo=invalid owner=none";
            }

            ZDO zdo = nview.GetZDO();
            return $"zdo={zdo.m_uid} owner={zdo.GetOwner()}";
        }

        internal static string CleanPrefabName(string name)
        {
            int cloneIndex = name.IndexOf("(Clone)", StringComparison.Ordinal);
            return cloneIndex >= 0 ? name.Substring(0, cloneIndex) : name;
        }

        public static void DestroyNearbyPrefabs(string pattern, float radius, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            if (ZNetScene.instance == null)
            {
                addOutput("ERROR: ZNetScene is not ready");
                return;
            }

            int[] counts = DestroyPrefabsAround(player.transform.position, new[] { pattern }, radius);
            addOutput($"OK: DESTROYED pattern={pattern} radius={radius:F1} count={counts[0]}");
        }

        /// <summary>
        /// cli_destroy_prefabs_at: what cli_destroy_nearby_prefabs does, around any loaded point
        /// instead of the player, with several patterns at once. Refuses a sphere that reaches into a
        /// zone whose objects are not all loaded, since what is not loaded cannot be found.
        /// </summary>
        public static void DestroyPrefabsAt(DestroyAtRequest request, Action<string> addOutput)
        {
            if (ZNetScene.instance == null || ZoneSystem.instance == null)
            {
                addOutput("ERROR: ZNetScene is not ready");
                return;
            }

            Vector3 centre = new Vector3(request.X, request.Y, request.Z);
            float r = request.Radius;
            // Every zone the sphere's square reaches, diagonals included, must have all its objects loaded.
            Vector2s low = ZoneSystem.GetZone(centre - new Vector3(r, 0, r));
            Vector2s high = ZoneSystem.GetZone(centre + new Vector3(r, 0, r));
            for (int zx = low.x; zx <= high.x; zx++)
            {
                for (int zz = low.y; zz <= high.y; zz++)
                {
                    Vector2s zone = new Vector2s(zx, zz);
                    if (!ZNetScene.instance.IsAreaReady(ZoneSystem.GetZonePos(zone)))
                    {
                        addOutput(string.Format(CultureInfo.InvariantCulture,
                            "ERROR: the area at {0:F1},{1:F1},{2:F1} (radius {3:F1}) is not loaded here (zone {4}); nothing destroyed. Load it first (it must be within this game's loaded zones)",
                            centre.x, centre.y, centre.z, r, zone));
                        return;
                    }
                }
            }

            int[] counts = DestroyPrefabsAround(centre, request.Patterns, r);
            int total = 0;
            foreach (int c in counts) total += c;
            addOutput(string.Format(CultureInfo.InvariantCulture, "OK: DESTROYED at={0:F1},{1:F1},{2:F1} radius={3:F1} total={4} counts={5}",
                centre.x, centre.y, centre.z, r, total, PrefabPatterns.FormatCounts(request.Patterns, counts)));
        }

        /// <summary>
        /// The one owner of destroying net objects by prefab-name pattern within a sphere: players
        /// excluded, each object once (counted to its first matching pattern), ownership claimed so
        /// the destroy reaches every peer.
        /// </summary>
        private static int[] DestroyPrefabsAround(Vector3 centre, IReadOnlyList<string> patterns, float radius)
        {
            Collider[] colliders = Physics.OverlapSphere(centre, radius);
            Dictionary<ZNetView, int> targets = new Dictionary<ZNetView, int>();
            foreach (Collider collider in colliders)
            {
                if (collider.GetComponentInParent<Player>() != null)
                {
                    continue;
                }

                ZNetView view = collider.GetComponentInParent<ZNetView>();
                if (view == null || !view.IsValid() || targets.ContainsKey(view))
                {
                    continue;
                }

                int match = PrefabPatterns.Match(CleanPrefabName(view.gameObject.name), patterns);
                if (match < 0)
                {
                    continue;
                }

                targets.Add(view, match);
            }

            int[] counts = new int[patterns.Count];
            foreach (KeyValuePair<ZNetView, int> target in targets)
            {
                target.Key.ClaimOwnership();
                ZNetScene.instance.Destroy(target.Key.gameObject);
                counts[target.Value]++;
            }

            return counts;
        }

        public static void DestroyNearbyCharacters(string requestedName, float radius, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            bool matchAll = requestedName.Equals("*", StringComparison.Ordinal);
            radius = Mathf.Clamp(radius, 1f, 120f);
            Vector3 playerPos = player.transform.position;
            Collider[] colliders = Physics.OverlapSphere(playerPos, radius);
            HashSet<Character> characters = new();
            foreach (Collider collider in colliders)
            {
                Character character = collider.GetComponentInParent<Character>();
                if (character == null || character is Player)
                    continue;
                if (!matchAll && !CharacterMatches(character, requestedName))
                    continue;

                characters.Add(character);
            }

            int destroyed = 0;
            foreach (Character character in characters)
            {
                GameObject gameObject = character.gameObject;
                if (ZNetScene.instance != null)
                {
                    ZNetScene.instance.Destroy(gameObject);
                }
                else
                {
                    UnityEngine.Object.Destroy(gameObject);
                }

                destroyed++;
            }

            addOutput($"OK: destroyedCharacters={destroyed} match={requestedName} radius={radius:F1}");
        }

        public static void SetNearbyCharacterHealth(string requestedName, float health, float radius, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            bool matchAll = requestedName.Equals("*", StringComparison.Ordinal);
            health = Mathf.Clamp(health, 1f, 10000f);
            radius = Mathf.Clamp(radius, 1f, 120f);
            Vector3 playerPos = player.transform.position;
            Collider[] colliders = Physics.OverlapSphere(playerPos, radius);
            HashSet<Character> characters = new();
            foreach (Collider collider in colliders)
            {
                Character character = collider.GetComponentInParent<Character>();
                if (character == null || character is Player || character.IsDead())
                    continue;
                if (!matchAll && !CharacterMatches(character, requestedName))
                    continue;

                characters.Add(character);
            }

            foreach (Character character in characters)
            {
                character.SetHealth(health);
            }

            addOutput($"OK: setHealthCharacters={characters.Count} match={requestedName} health={health:F1} radius={radius:F1}");
        }

        public static void FreezeNearestCharacter(string requestedName, float radius, Action<string> addOutput)
        {
            Character? character = FindNearestCharacter(requestedName, radius, out string bestName, out float bestDistance);
            if (character == null)
            {
                addOutput($"ERROR: No non-player character matching '{requestedName}' found within {radius:F1}m");
                return;
            }

            FreezeCharacter(character.gameObject, character.transform.position, character.transform.rotation);
            addOutput($"OK: Frozen {bestName} at distance {bestDistance:F1}m");
        }

        public static void AimAtPoint(Vector3 point, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            Vector3 origin = player.GetEyePoint();
            Vector3 direction = point - origin;
            if (direction.sqrMagnitude < 0.001f)
            {
                addOutput("ERROR: Aim target is too close to player eye position");
                return;
            }

            player.AttackTowardsPlayerLookDir = true;
            player.SetLookDir(direction.normalized);
            player.FaceLookDirection();
            addOutput($"OK: Aimed at {point.x:F2},{point.y:F2},{point.z:F2}");
        }

        /// <summary>
        /// One deterministic camera framing: enable the game's free-fly camera if it
        /// is not active, drop its smoothing so the pose does not lag, then write the
        /// yaw/pitch the free-fly update derives the rotation from every frame (a bare
        /// LookAt would be overwritten on the next LateUpdate).
        /// </summary>
        public static void FreeFlyPose(Vector3 position, Vector3 target, Action<string> addOutput)
        {
            GameCamera camera = GameCamera.instance;
            if (camera == null)
            {
                addOutput("ERROR: GameCamera not available");
                return;
            }

            Vector3 direction = target - position;
            if (direction.sqrMagnitude < 0.001f)
            {
                addOutput("ERROR: Look target coincides with the camera position");
                return;
            }

            CinematicCamera.StopForManualPose();
            CinematicCamera.TakeFreeFly(camera);
            CinematicCamera.SetPose(camera, position, target, out float yaw, out float pitch);
            addOutput($"OK: freefly camera at {position.x:F1},{position.y:F1},{position.z:F1} yaw={yaw:F1} pitch={pitch:F1}");
        }

        public static void GeneratorAt(IReadOnlyList<float[]> points, Action<string> addOutput)
        {
            WorldGenerator world = WorldGenerator.instance;
            if (world == null || world.m_world == null || ZoneSystem.instance == null)
            {
                addOutput("ERROR: GENERATOR_AT no world loaded");
                return;
            }
            HeightmapBlend? blend = HeightmapBlend.Create(world, out string blendError);
            if (blend == null)
            {
                addOutput("ERROR: GENERATOR_AT blended_height unavailable: " + blendError);
                return;
            }
            foreach (float[] point in points)
            {
                float x = point[0], z = point[1];
                WorldDumpSample sample = SampleGenerator(world, blend, x, z);
                addOutput("GENERATOR " + WorldDumpGrid.Format(x) + "," + WorldDumpGrid.Format(z)
                    + " height=" + WorldDumpGrid.Format(sample.Height)
                    + " blended_height=" + WorldDumpGrid.Format(sample.BlendedHeight)
                    + " biome=" + sample.Biome
                    + " river=" + WorldDumpGrid.Format(sample.River)
                    + " river_width=" + WorldDumpGrid.Format(sample.RiverWidth)
                    + " base_height=" + WorldDumpGrid.Format(sample.BaseHeight));
            }
            addOutput(FormattableString.Invariant($"OK: GENERATOR_AT samples={points.Count} world={world.m_world.m_name} uid={world.m_world.m_uid}"));
        }

        /// <summary>The one reading of the generator that cli_world_dump and cli_generator_at both write.</summary>
        private static WorldDumpSample SampleGenerator(WorldGenerator world, HeightmapBlend blend, float x, float z)
        {
            float height = world.GetHeight(x, z);
            Heightmap.Biome biome = world.GetBiome(x, z);
            world.GetRiverWeight(x, z, out float river, out float riverWidth);
            float baseHeight = world.GetBaseHeight(x, z, menuTerrain: false);
            return new WorldDumpSample(height, biome.ToString(), river, riverWidth, baseHeight, blend.At(x, z, biome, height));
        }

        public static void WorldDump(int step, string? directory, Action<string> addOutput,
            float? windowCenterX = null, float? windowCenterZ = null, float? windowHalf = null)
        {
            WorldGenerator world = WorldGenerator.instance;
            if (world == null)
            {
                addOutput("ERROR: WorldGenerator not available");
                return;
            }

            const float halfExtent = 10000f;
            bool windowed = windowCenterX.HasValue && windowCenterZ.HasValue && windowHalf.HasValue;
            if (!WorldDumpGrid.IsAllowedStep(step, windowed))
            {
                addOutput("ERROR: " + WorldDumpGrid.StepRule);
                return;
            }
            bool anyWindow = windowCenterX.HasValue || windowCenterZ.HasValue || windowHalf.HasValue;
            string windowSpec = string.Format(CultureInfo.InvariantCulture, "{0},{1},{2}", windowCenterX, windowCenterZ, windowHalf);
            if (anyWindow && (!windowed || !WorldDumpGrid.TryParseWindow(windowSpec, out _, out _, out _)))
            {
                addOutput("ERROR: invalid world dump window");
                return;
            }
            float x0 = windowed ? windowCenterX!.Value - windowHalf!.Value : -halfExtent;
            float x1 = windowed ? windowCenterX!.Value + windowHalf!.Value : halfExtent;
            float z0 = windowed ? windowCenterZ!.Value - windowHalf!.Value : -halfExtent;
            float z1 = windowed ? windowCenterZ!.Value + windowHalf!.Value : halfExtent;

            int ixFrom = Mathf.Max(WorldDumpGrid.From(x0, step), WorldDumpGrid.From(-halfExtent, step));
            int ixTo = Mathf.Min(WorldDumpGrid.To(x1, step), WorldDumpGrid.To(halfExtent, step));
            int izFrom = Mathf.Max(WorldDumpGrid.From(z0, step), WorldDumpGrid.From(-halfExtent, step));
            int izTo = Mathf.Min(WorldDumpGrid.To(z1, step), WorldDumpGrid.To(halfExtent, step));

            if (ixTo < ixFrom || izTo < izFrom)
            {
                addOutput("ERROR: WORLD_DUMP window holds no lattice sample at this step");
                return;
            }

            if (!WorldDumpGrid.TrySampleCount(ixFrom, ixTo, izFrom, izTo, step, windowed, out long expectedSamples))
            {
                addOutput(FormattableString.Invariant($"ERROR: WORLD_DUMP exceeds {WorldDumpGrid.MaximumSamples} samples; use --window or a larger step"));
                return;
            }
            HeightmapBlend? blend = HeightmapBlend.Create(world, out string blendError);
            if (blend == null)
            {
                addOutput("ERROR: WORLD_DUMP blended_height unavailable: " + blendError);
                return;
            }
            string dir = string.IsNullOrWhiteSpace(directory) ? BuildWorldDumpDirectory() : directory!;
            Directory.CreateDirectory(dir);
            CultureInfo invariant = CultureInfo.InvariantCulture;
            string worldName = windowed
                ? string.Format(invariant, "world.win_{0:R}_{1:R}_{2:R}_s{3}.csv",
                    windowCenterX!.Value, windowCenterZ!.Value, windowHalf!.Value, step)
                : "world.csv";
            string worldPath = Path.Combine(dir, worldName);
            string locationsPath = Path.Combine(dir, "locations.csv");
            Stopwatch stopwatch = Stopwatch.StartNew();

            int samples;
            using (StreamWriter writer = new StreamWriter(worldPath, false, new System.Text.UTF8Encoding(false)))
            {
                samples = WorldDumpGrid.Write(writer, ixFrom, ixTo, izFrom, izTo, step,
                    (x, z) => SampleGenerator(world, blend, x, z));
            }

            if (samples != expectedSamples)
            {
                addOutput($"ERROR: WORLD_DUMP incomplete: expected={expectedSamples} actual={samples}");
                return;
            }
            if (windowed)
            {
                addOutput(FormattableString.Invariant($"OK: WORLD_DUMP samples={samples} step={step} window={windowCenterX!.Value:F0},{windowCenterZ!.Value:F0},{windowHalf!.Value:F0} extent={WorldDumpGrid.At(ixFrom, step):F0},{WorldDumpGrid.At(izFrom, step):F0}..{WorldDumpGrid.At(ixTo, step):F0},{WorldDumpGrid.At(izTo, step):F0} ms={stopwatch.ElapsedMilliseconds} world={worldPath}"));
                return;
            }

            int locations = 0;
            using (StreamWriter writer = new StreamWriter(locationsPath, false, new System.Text.UTF8Encoding(false)))
            {
                writer.WriteLine("name,x,z,radius");
                IEnumerable<ZoneSystem.LocationInstance>? list = ZoneSystem.instance != null ? ZoneSystem.instance.GetLocationList() : null;
                if (list != null)
                {
                    foreach (ZoneSystem.LocationInstance location in list)
                    {
                        string name = location.m_location.m_prefabName;
                        writer.WriteLine(name + "," + WorldDumpGrid.Format(location.m_position.x) + "," + WorldDumpGrid.Format(location.m_position.z)
                            + "," + WorldDumpGrid.Format(location.m_location.m_exteriorRadius));
                        locations++;
                    }
                }
            }

            addOutput($"OK: WORLD_DUMP samples={samples} step={step} locations={locations} ms={stopwatch.ElapsedMilliseconds} world={worldPath} locations_file={locationsPath}");
        }

        private static string BuildWorldDumpDirectory()
        {
            string worldName = WorldGenerator.instance != null && WorldGenerator.instance.m_world != null
                ? WorldGenerator.instance.m_world.m_name
                : "unknown-world";
            return Path.Combine(Utils.GetSaveDataPath(FileHelpers.FileSource.Local), "valheimCLI", "world-dumps", worldName);
        }

        public static void ZoneReady(float x, float z, float radius, Action<string> addOutput)
        {
            if (ZoneSystem.instance == null || ZNetScene.instance == null)
            {
                addOutput("ZONE_READY ready=false reason=no-world");
                return;
            }

            Vector2s min = ZoneSystem.GetZone(new Vector3(x - radius, 0f, z - radius));
            Vector2s max = ZoneSystem.GetZone(new Vector3(x + radius, 0f, z + radius));
            int zones = 0;
            int loaded = 0;
            for (int zx = min.x; zx <= max.x; zx++)
            {
                for (int zy = min.y; zy <= max.y; zy++)
                {
                    zones++;
                    if (ZoneSystem.instance.IsZoneLoaded(new Vector2s(zx, zy)))
                    {
                        loaded++;
                    }
                }
            }

            int objects = 0;
            float radiusSq = radius * radius;
            foreach (ZNetView view in ZNetScene.instance.m_instances.Values)
            {
                if (view == null || !view.IsValid())
                {
                    continue;
                }

                Vector3 position = view.transform.position;
                float dx = position.x - x;
                float dz = position.z - z;
                if (dx * dx + dz * dz <= radiusSq)
                {
                    objects++;
                }
            }

            bool ready = zones > 0 && loaded == zones;
            addOutput($"ZONE_READY ready={(ready ? "true" : "false")} zones={zones} loaded={loaded} objects={objects} radius={radius:F0}");
        }

        public static void ClearView(float x, float z, float radius, Action<string> addOutput)
        {
            if (ZNetScene.instance == null)
            {
                addOutput("ERROR: world not loaded");
                return;
            }

            Dictionary<string, int> byKind = new Dictionary<string, int>();
            List<ZNetView> victims = CollectClearViewTargets(x, z, radius, byKind);
            DestroyViews(victims);
            string summary = string.Join(" ", byKind.Select(kv => $"{kv.Key}={kv.Value}"));
            addOutput($"OK: CLEAR_VIEW removed={victims.Count} radius={radius:F0} at={x:F0},{z:F0} {summary}".TrimEnd());
        }

        /// <summary>Trees, logs, rocks and other destructibles within the radius (pieces, characters, items, locations excluded).</summary>
        public static List<ZNetView> CollectClearViewTargets(float x, float z, float radius, Dictionary<string, int> byKind)
        {
            List<ZNetView> victims = new List<ZNetView>();
            float radiusSq = radius * radius;
            foreach (ZNetView view in ZNetScene.instance.m_instances.Values)
            {
                if (view == null || !view.IsValid())
                {
                    continue;
                }

                Vector3 position = view.transform.position;
                float dx = position.x - x;
                float dz = position.z - z;
                if (dx * dx + dz * dz > radiusSq)
                {
                    continue;
                }

                GameObject go = view.gameObject;
                if (go.GetComponent<Piece>() != null || go.GetComponent<Character>() != null ||
                    go.GetComponent<ItemDrop>() != null || go.GetComponent<LocationProxy>() != null)
                {
                    continue;
                }

                string? kind = null;
                if (go.GetComponent<TreeBase>() != null)
                {
                    kind = "tree";
                }
                else if (go.GetComponent<TreeLog>() != null)
                {
                    kind = "log";
                }
                else if (go.GetComponent<MineRock5>() != null || go.GetComponent<MineRock>() != null)
                {
                    kind = "rock";
                }
                else if (go.GetComponent<Destructible>() != null)
                {
                    kind = "destructible";
                }

                if (kind == null)
                {
                    continue;
                }

                victims.Add(view);
                byKind.TryGetValue(kind, out int count);
                byKind[kind] = count + 1;
            }

            return victims;
        }

        public static void DestroyViews(List<ZNetView> victims)
        {
            foreach (ZNetView view in victims)
            {
                if (view != null && view.IsValid())
                {
                    ZNetScene.instance.Destroy(view.gameObject);
                }
            }

        }

        private static string DescribeDamageVisual(WearNTear wearNTear)
        {
            if (wearNTear.m_new == null && wearNTear.m_worn == null && wearNTear.m_broken == null)
            {
                return "none";
            }

            if (wearNTear.m_broken != null && wearNTear.m_broken.activeSelf)
            {
                return "broken";
            }

            if (wearNTear.m_worn != null && wearNTear.m_worn.activeSelf)
            {
                return "worn";
            }

            return "new";
        }

        private static bool PieceMatches(ZNetView view, Vector3 origin, float radius, string? filter, out WearNTear wearNTear)
        {
            wearNTear = null!;
            if (view == null || !view.IsValid())
            {
                return false;
            }

            if (Vector3.Distance(view.transform.position, origin) > radius)
            {
                return false;
            }

            WearNTear component = view.GetComponent<WearNTear>();
            if (component == null)
            {
                return false;
            }

            if (!string.IsNullOrEmpty(filter) && view.name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }

            wearNTear = component;
            return true;
        }

        public static void PieceHealth(float radius, string? filter, Action<string> addOutput)
        {
            if (Player.m_localPlayer == null || ZNetScene.instance == null)
            {
                addOutput("ERROR: No local player or world");
                return;
            }

            Vector3 origin = Player.m_localPlayer.transform.position;
            int total = 0;
            Dictionary<string, int> byVisual = new Dictionary<string, int>();
            const int maxLines = 40;
            foreach (KeyValuePair<ZDO, ZNetView> entry in ZNetScene.instance.m_instances)
            {
                if (entry.Key == null || !PieceMatches(entry.Value, origin, radius, filter, out WearNTear wearNTear))
                {
                    continue;
                }

                total++;
                float stored = entry.Key.GetFloat(ZDOVars.s_health, -1f);
                string visual = DescribeDamageVisual(wearNTear);
                byVisual.TryGetValue(visual, out int count);
                byVisual[visual] = count + 1;
                if (total <= maxLines)
                {
                    Vector3 position = entry.Value.transform.position;
                    float pct = stored >= 0f && wearNTear.m_health > 0f ? stored / wearNTear.m_health * 100f : -1f;
                    addOutput($"PIECE {entry.Value.name.Replace("(Clone)", "")} stored={stored:F1} full={wearNTear.m_health:F0} pct={pct:F0} visual={visual} pos={position.x:F1},{position.y:F1},{position.z:F1}");
                }
            }

            string summary = string.Join(" ", byVisual.Select(kv => $"{kv.Key}={kv.Value}"));
            addOutput($"OK: PIECE_HEALTH total={total} listed={Math.Min(total, maxLines)} radius={radius:F0} {summary}".TrimEnd());
        }

        public static void PieceSetHealth(float pct, float radius, string? filter, Action<string> addOutput)
        {
            if (Player.m_localPlayer == null || ZNetScene.instance == null)
            {
                addOutput("ERROR: No local player or world");
                return;
            }

            Vector3 origin = Player.m_localPlayer.transform.position;
            int changed = 0;
            foreach (KeyValuePair<ZDO, ZNetView> entry in ZNetScene.instance.m_instances)
            {
                if (entry.Key == null || !PieceMatches(entry.Value, origin, radius, filter, out WearNTear wearNTear))
                {
                    continue;
                }

                float health = wearNTear.m_health * pct / 100f;
                entry.Key.Set(ZDOVars.s_health, health);
                // Vanilla refreshes the damage visual through this RPC on every client, the owner included.
                entry.Value.InvokeRPC(ZNetView.Everybody, "RPC_HealthChanged", health);
                changed++;
            }

            addOutput($"OK: PIECE_SET_HEALTH changed={changed} pct={pct:F0} radius={radius:F0}");
        }

        public static void AimAtNearestCharacter(string requestedName, float radius, float heightOffset, Action<string> addOutput)
        {
            Character? character = FindNearestCharacter(requestedName, radius, out string bestName, out float bestDistance);
            if (character == null)
            {
                addOutput($"ERROR: No non-player character matching '{requestedName}' found within {radius:F1}m");
                return;
            }

            Vector3 point = character.GetCenterPoint() + Vector3.up * heightOffset;
            AimAtPoint(point, addOutput);
            addOutput($"OK: Aim target={bestName} distance={bestDistance:F1}m point={point.x:F2},{point.y:F2},{point.z:F2}");
        }

        public static void FireCurrentWeapon(float holdSeconds, float waitLoadedSeconds, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            ItemDrop.ItemData weapon = player.GetCurrentWeapon();
            if (weapon == null)
            {
                addOutput("ERROR: No current weapon equipped");
                return;
            }

            if (valheimCLIPlugin.Instance == null)
            {
                addOutput("ERROR: valheimCLI plugin instance is not available");
                return;
            }

            holdSeconds = Mathf.Clamp(holdSeconds, 0.05f, 10f);
            waitLoadedSeconds = Mathf.Clamp(waitLoadedSeconds, 0f, 30f);
            StandardPack.Module.Run(FireCurrentWeaponRoutine(holdSeconds, waitLoadedSeconds));
            addOutput($"OK: Queued fire currentWeapon='{weapon.m_shared.m_name}' holdSeconds={holdSeconds:F2} waitLoadedSeconds={waitLoadedSeconds:F1}");
        }

        public static void HoldAttack(float seconds, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            ItemDrop.ItemData weapon = player.GetCurrentWeapon();
            if (weapon == null)
            {
                addOutput("ERROR: No current weapon equipped");
                return;
            }

            if (valheimCLIPlugin.Instance == null)
            {
                addOutput("ERROR: valheimCLI plugin instance is not available");
                return;
            }

            seconds = Mathf.Clamp(seconds, 0.2f, 15f);
            StandardPack.Module.Run(HoldAttackRoutine(seconds));
            addOutput($"OK: Queued hold attack currentWeapon='{weapon.m_shared.m_name}' seconds={seconds:F1}");
        }

        private static void SpawnPrefabAt(GameObject prefab, string resolvedName, Vector3 basePosition, int count, int level, float radius, string positionLabel, Action<string> addOutput)
        {
            List<string> zdoIds = new();
            for (int i = 0; i < count; i++)
            {
                Vector3 offset = count == 1 ? Vector3.zero : UnityEngine.Random.insideUnitSphere * Math.Min(radius, 10f);
                offset.y = 0f;
                Vector3 spawnPosition = basePosition + offset;
                if (prefab.GetComponent<Character>() != null && ZoneSystem.instance != null && ZoneSystem.instance.GetGroundHeight(spawnPosition, out float groundY))
                {
                    spawnPosition.y = groundY;
                }
                GameObject spawned = UnityEngine.Object.Instantiate(prefab, spawnPosition, Quaternion.identity);

                if (level > 1)
                {
                    ItemDrop itemDrop = spawned.GetComponent<ItemDrop>();
                    if (itemDrop != null)
                    {
                        itemDrop.SetQuality(Mathf.Min(level, 4));
                    }
                    spawned.GetComponent<Character>()?.SetLevel(level);
                }

                ZNetView nview = spawned.GetComponent<ZNetView>();
                if (nview != null && nview.IsValid())
                {
                    zdoIds.Add(nview.GetZDO().m_uid.ToString());
                }
            }

            string zdoText = zdoIds.Count > 0 ? string.Join(",", zdoIds) : "none";
            addOutput($"OK: Spawned {count}x {resolvedName} {positionLabel} {basePosition.x:F1},{basePosition.y:F1},{basePosition.z:F1}; zdo={zdoText}");
        }

        public static void PickNearest(string requestedName, float radius, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            string requested = requestedName.Trim();
            Vector3 playerPos = player.transform.position;
            Collider[] colliders = Physics.OverlapSphere(playerPos, radius);
            Pickable? bestPickable = null;
            PickableItem? bestPickableItem = null;
            string bestName = "";
            float bestDistance = float.MaxValue;

            foreach (Collider collider in colliders)
            {
                Pickable pickable = collider.GetComponentInParent<Pickable>();
                if (pickable != null && pickable.CanBePicked() && PickableMatches(pickable, requested))
                {
                    float distance = Vector3.Distance(playerPos, pickable.transform.position);
                    if (distance < bestDistance)
                    {
                        bestPickable = pickable;
                        bestPickableItem = null;
                        bestName = GetPickableName(pickable);
                        bestDistance = distance;
                    }
                }

                PickableItem pickableItem = collider.GetComponentInParent<PickableItem>();
                if (pickableItem != null && PickableItemMatches(pickableItem, requested))
                {
                    float distance = Vector3.Distance(playerPos, pickableItem.transform.position);
                    if (distance < bestDistance)
                    {
                        bestPickable = null;
                        bestPickableItem = pickableItem;
                        bestName = GetPickableItemName(pickableItem);
                        bestDistance = distance;
                    }
                }
            }

            if (bestPickable != null)
            {
                bool result = bestPickable.Interact(player, false, false);
                addOutput($"OK: Picked {bestName} at distance {bestDistance:F1}m (result={result})");
                return;
            }

            if (bestPickableItem != null)
            {
                bool result = bestPickableItem.Interact(player, false, false);
                addOutput($"OK: Picked {bestName} at distance {bestDistance:F1}m (result={result})");
                return;
            }

            addOutput($"ERROR: No pickable matching '{requestedName}' found within {radius:F1}m");
        }

        public static void DamageNearestCharacter(string requestedName, float damage, float radius, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            if (damage <= 0f)
            {
                addOutput("ERROR: Damage must be greater than zero");
                return;
            }

            string requested = requestedName.Trim();
            Vector3 playerPos = player.transform.position;
            Collider[] colliders = Physics.OverlapSphere(playerPos, radius);
            Character? bestCharacter = null;
            string bestName = "";
            float bestDistance = float.MaxValue;

            foreach (Collider collider in colliders)
            {
                Character character = collider.GetComponentInParent<Character>();
                if (character == null || character is Player || character.IsDead())
                    continue;
                if (!CharacterMatches(character, requested))
                    continue;

                float distance = Vector3.Distance(playerPos, character.transform.position);
                if (distance < bestDistance)
                {
                    bestCharacter = character;
                    bestName = GetCharacterName(character);
                    bestDistance = distance;
                }
            }

            if (bestCharacter == null)
            {
                addOutput($"ERROR: No non-player character matching '{requestedName}' found within {radius:F1}m");
                return;
            }

            Vector3 direction = bestCharacter.transform.position - player.transform.position;
            HitData hit = new()
            {
                m_hitType = HitData.HitType.PlayerHit,
                m_skill = Skills.SkillType.Clubs,
                m_point = bestCharacter.transform.position + Vector3.up,
                m_dir = direction.sqrMagnitude > 0.01f ? direction.normalized : player.transform.forward,
                m_pushForce = 2f,
                m_backstabBonus = 1f,
                m_staggerMultiplier = 1f,
                m_dodgeable = true,
                m_blockable = true,
            };
            hit.m_damage.m_blunt = damage;
            hit.SetAttacker(player);
            bestCharacter.Damage(hit);
            addOutput($"OK: Damaged {bestName} for {damage:F1} blunt damage at distance {bestDistance:F1}m");
        }

        public static void SendChatRpc(string text, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            if (ZRoutedRpc.instance == null)
            {
                addOutput("ERROR: ZRoutedRpc is not available");
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(
                ZRoutedRpc.Everybody,
                "ChatMessage",
                player.GetHeadPoint(),
                (int)Talker.Type.Shout,
                UserInfo.GetLocalUser(),
                text);
            addOutput("OK: Sent ChatMessage routed RPC");
        }

        public static void SendDamageRpcToNearestCharacter(string requestedName, float damage, float radius, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            if (damage <= 0f)
            {
                addOutput("ERROR: Damage must be greater than zero");
                return;
            }

            Character? character = FindNearestCharacter(requestedName, radius, out string bestName, out float bestDistance);
            if (character == null)
            {
                addOutput($"ERROR: No non-player character matching '{requestedName}' found within {radius:F1}m");
                return;
            }

            ZNetView nview = character.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid())
            {
                addOutput($"ERROR: Character '{bestName}' has no valid ZNetView");
                return;
            }

            if (ZRoutedRpc.instance == null)
            {
                addOutput("ERROR: ZRoutedRpc is not available");
                return;
            }

            HitData hit = BuildPlayerHit(player, character.transform.position, damage);
            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, nview.GetZDO().m_uid, "RPC_Damage", hit);
            addOutput($"OK: Sent RPC_Damage for {bestName} at distance {bestDistance:F1}m");
        }

        public static void SendDamageRpcBurstToNearestCharacter(string requestedName, float damage, float radius, int count, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            if (ZRoutedRpc.instance == null)
            {
                addOutput("ERROR: ZRoutedRpc is not available");
                return;
            }

            if (damage <= 0f)
            {
                addOutput("ERROR: Damage must be greater than zero");
                return;
            }

            if (count <= 0)
            {
                addOutput("ERROR: Count must be greater than zero");
                return;
            }

            count = Math.Min(count, 500);
            Character? character = FindNearestCharacter(requestedName, radius, out string bestName, out float bestDistance);
            if (character == null)
            {
                addOutput($"ERROR: No non-player character matching '{requestedName}' found within {radius:F1}m");
                return;
            }

            ZNetView nview = character.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid())
            {
                addOutput($"ERROR: Character '{bestName}' has no valid ZNetView");
                return;
            }

            ZDOID targetZdo = nview.GetZDO().m_uid;
            long totalTicks = 0L;
            long maxTicks = 0L;
            Stopwatch totalStopwatch = Stopwatch.StartNew();

            for (int i = 0; i < count; i++)
            {
                HitData hit = BuildPlayerHit(player, character.transform.position, damage);
                long started = Stopwatch.GetTimestamp();
                ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, targetZdo, "RPC_Damage", hit);
                long elapsed = Stopwatch.GetTimestamp() - started;
                totalTicks += elapsed;
                if (elapsed > maxTicks)
                    maxTicks = elapsed;
            }

            totalStopwatch.Stop();
            double averageMilliseconds = totalTicks * 1000.0 / Stopwatch.Frequency / count;
            double maxMilliseconds = maxTicks * 1000.0 / Stopwatch.Frequency;
            addOutput($"OK: Sent RPC_Damage burst count={count} target={bestName} targetZdo={targetZdo} distance={bestDistance:F1}m avgMs={averageMilliseconds:F4} maxMs={maxMilliseconds:F4} totalMs={totalStopwatch.Elapsed.TotalMilliseconds:F4}");
        }

        public static void SendInteractionRpcToNearest(string kind, string requestedName, float radius, Action<string> addOutput)
        {
            string normalizedKind = kind.Trim().ToLowerInvariant();
            switch (normalizedKind)
            {
                case "door":
                    SendObjectRpc<Door>(requestedName, radius, "UseDoor", addOutput, true);
                    return;
                case "container":
                    long playerId = Game.instance != null ? Game.instance.GetPlayerProfile().GetPlayerID() : 0L;
                    if (playerId == 0L)
                    {
                        addOutput("ERROR: No player profile ID found");
                        return;
                    }
                    SendObjectRpc<Container>(requestedName, radius, "RequestOpen", addOutput, playerId);
                    return;
                case "pickable":
                    SendObjectRpc<Pickable>(requestedName, radius, "RPC_Pick", addOutput, 0);
                    return;
                default:
                    addOutput("ERROR: Type must be door, container, or pickable");
                    return;
            }
        }

        public static void CheckGlobalKey(string key, Action<string> addOutput)
        {
            if (ZoneSystem.instance == null)
            {
                addOutput("ERROR: ZoneSystem not available");
                return;
            }

            string normalizedKey = key.Trim();
            if (normalizedKey.Length == 0)
            {
                addOutput("ERROR: Global key is empty");
                return;
            }

            bool isSet = ZoneSystem.instance.GetGlobalKey(normalizedKey);
            addOutput($"OK: globalKey={normalizedKey} set={isSet}");
        }

        public static void PrintVisibleStoreItems(Action<string> addOutput)
        {
            if (StoreGui.instance == null || !StoreGui.IsVisible())
            {
                addOutput("ERROR: Store is not visible");
                return;
            }

            Trader? trader = StoreGuiTraderField?.GetValue(StoreGui.instance) as Trader;
            if (trader == null)
            {
                addOutput("ERROR: Store trader is not available");
                return;
            }

            PrintTraderItems(trader, "visible-store", 0f, addOutput);
        }

        public static void PrintNearestTraderItems(float radius, string requestedName, Action<string> addOutput)
        {
            radius = Mathf.Clamp(radius, 0.5f, 80f);
            Trader? trader = FindNearestComponent<Trader>(requestedName, radius, out _, out float distance);
            if (trader == null)
            {
                string target = string.IsNullOrWhiteSpace(requestedName) ? "trader" : $"trader matching '{requestedName}'";
                addOutput($"ERROR: No {target} found within {radius:F1}m");
                return;
            }

            PrintTraderItems(trader, "nearest-trader", distance, addOutput);
        }

        public static void InteractNearestTrader(float radius, string requestedName, Action<string> addOutput)
        {
            radius = Mathf.Clamp(radius, 0.5f, 80f);
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            Trader? trader = FindNearestComponent<Trader>(requestedName, radius, out string bestName, out float distance);
            if (trader == null)
            {
                string target = string.IsNullOrWhiteSpace(requestedName) ? "trader" : $"trader matching '{requestedName}'";
                addOutput($"ERROR: No {target} found within {radius:F1}m");
                return;
            }

            bool result = trader.Interact(player, false, false);
            bool storeVisible = StoreGui.instance != null && StoreGui.IsVisible();
            addOutput($"OK: Interacted with trader={bestName} distance={distance:F1}m result={result} storeVisible={storeVisible}");
        }

        private static void PrintTraderItems(Trader trader, string source, float distance, Action<string> addOutput)
        {
            List<Trader.TradeItem> items = trader.GetAvailableItems();
            string traderName = Utils.GetPrefabName(trader.gameObject);
            string distanceText = distance > 0f ? $" distance={distance:F1}m" : "";
            addOutput($"OK: {source} trader={traderName}{distanceText} itemCount={items.Count}");

            foreach (Trader.TradeItem item in items)
            {
                string prefabName = item.m_prefab != null ? item.m_prefab.name : "<null>";
                string displayName = item.m_prefab?.m_itemData?.m_shared?.m_name ?? "";
                string requiredKey = item.m_requiredGlobalKey ?? "";
                addOutput($"ITEM: prefab={prefabName} name={displayName} price={item.m_price} stack={item.m_stack} requiredGlobalKey={requiredKey}");
            }
        }

        private static void SendObjectRpc<T>(string requestedName, float radius, string methodName, Action<string> addOutput, params object[] parameters)
            where T : Component
        {
            T? component = FindNearestComponent<T>(requestedName, radius, out string bestName, out float bestDistance);
            if (component == null)
            {
                addOutput($"ERROR: No {typeof(T).Name} matching '{requestedName}' found within {radius:F1}m");
                return;
            }

            ZNetView nview = component.GetComponentInParent<ZNetView>();
            if (nview == null || !nview.IsValid())
            {
                addOutput($"ERROR: Object '{bestName}' has no valid ZNetView");
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, nview.GetZDO().m_uid, methodName, parameters);
            addOutput($"OK: Sent {methodName} for {bestName} at distance {bestDistance:F1}m");
        }

        private static Character? FindNearestCharacter(string requestedName, float radius, out string bestName, out float bestDistance)
        {
            Player player = Player.m_localPlayer;
            bestName = "";
            bestDistance = float.MaxValue;
            Character? bestCharacter = null;
            if (player == null)
                return null;

            Vector3 playerPos = player.transform.position;
            foreach (Collider collider in Physics.OverlapSphere(playerPos, radius))
            {
                Character character = collider.GetComponentInParent<Character>();
                if (character == null || character is Player || character.IsDead())
                    continue;
                if (!CharacterMatches(character, requestedName))
                    continue;

                float distance = Vector3.Distance(playerPos, character.transform.position);
                if (distance < bestDistance)
                {
                    bestCharacter = character;
                    bestName = GetCharacterName(character);
                    bestDistance = distance;
                }
            }

            return bestCharacter;
        }

        private static T? FindNearestComponent<T>(string requestedName, float radius, out string bestName, out float bestDistance)
            where T : Component
        {
            Player player = Player.m_localPlayer;
            bestName = "";
            bestDistance = float.MaxValue;
            T? bestComponent = null;
            if (player == null)
                return null;

            Vector3 playerPos = player.transform.position;
            foreach (Collider collider in Physics.OverlapSphere(playerPos, radius))
            {
                T component = collider.GetComponentInParent<T>();
                if (component == null)
                    continue;
                if (!ObjectMatches(component.gameObject, requestedName))
                    continue;

                float distance = Vector3.Distance(playerPos, component.transform.position);
                if (distance < bestDistance)
                {
                    bestComponent = component;
                    bestName = Utils.GetPrefabName(component.gameObject);
                    bestDistance = distance;
                }
            }

            return bestComponent;
        }

        private static bool ObjectMatches(GameObject gameObject, string requestedName)
        {
            string requested = requestedName.Trim();
            if (requested.Length == 0)
                return true;

            string prefabName = Utils.GetPrefabName(gameObject);
            string objectName = gameObject.name.Replace("(Clone)", "").Trim();
            return prefabName.Equals(requested, StringComparison.OrdinalIgnoreCase) ||
                   objectName.Equals(requested, StringComparison.OrdinalIgnoreCase) ||
                   prefabName.IndexOf(requested, StringComparison.OrdinalIgnoreCase) >= 0 ||
                   objectName.IndexOf(requested, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static HitData BuildPlayerHit(Player player, Vector3 targetPosition, float damage)
        {
            Vector3 direction = targetPosition - player.transform.position;
            HitData hit = new()
            {
                m_hitType = HitData.HitType.PlayerHit,
                m_skill = Skills.SkillType.Clubs,
                m_point = targetPosition + Vector3.up,
                m_dir = direction.sqrMagnitude > 0.01f ? direction.normalized : player.transform.forward,
                m_pushForce = 2f,
                m_backstabBonus = 1f,
                m_staggerMultiplier = 1f,
                m_dodgeable = true,
                m_blockable = true,
            };
            hit.m_damage.m_blunt = damage;
            hit.SetAttacker(player);
            return hit;
        }

        public static void SetGuardianPower(string powerName, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            string power = powerName.Trim();
            if (string.IsNullOrWhiteSpace(power))
            {
                addOutput("ERROR: Guardian power name is empty");
                return;
            }

            int hash = power.GetStableHashCode();
            StatusEffect? statusEffect = ObjectDB.instance != null ? ObjectDB.instance.GetStatusEffect(hash) : null;
            if (statusEffect == null)
            {
                addOutput($"ERROR: Guardian power '{power}' was not found");
                return;
            }

            player.SetGuardianPower(power);
            player.m_guardianPowerCooldown = 0f;
            addOutput($"OK: Guardian power set to {power}");
        }

        public static void SetDeathlinkChoice(string choiceName, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            Assembly? deathlinkAssembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(assembly => assembly.GetName().Name.Equals("Deathlink", StringComparison.OrdinalIgnoreCase));
            if (deathlinkAssembly == null)
            {
                addOutput("ERROR: Deathlink assembly is not loaded");
                return;
            }

            Type? dataObjectsType = deathlinkAssembly.GetType("Deathlink.Common.DataObjects");
            Type? configDataType = deathlinkAssembly.GetType("Deathlink.Common.DeathConfigurationData");
            if (dataObjectsType == null || configDataType == null)
            {
                addOutput("ERROR: Deathlink configuration types were not found");
                return;
            }

            FieldInfo? levelsField = configDataType.GetField("DeathLevels", BindingFlags.Public | BindingFlags.Static);
            object? levelsValue = levelsField?.GetValue(null);
            string choice = choiceName.Trim();
            string? actualChoice = FindDictionaryKey(levelsValue, choice);
            if (actualChoice == null)
            {
                addOutput($"ERROR: Deathlink choice '{choiceName}' was not found");
                return;
            }

            string key = dataObjectsType.GetField("DeathChoiceKey", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as string ?? "DL_DeathChoice";
            player.RemoveUniqueKeyValue(key);
            player.AddUniqueKeyValue(key, actualChoice);
            configDataType.GetMethod("CheckAndSetPlayerDeathConfig", BindingFlags.Public | BindingFlags.Static)?.Invoke(null, new object[] { player });

            addOutput($"OK: Deathlink choice set to {actualChoice}");
        }

        public static void Walk(float seconds, bool run, Action<string> addOutput)
        {
            if (seconds <= 0f)
            {
                addOutput("ERROR: Walk duration must be greater than zero");
                return;
            }

            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            if (valheimCLIPlugin.Instance == null)
            {
                addOutput("ERROR: valheimCLI plugin instance is not available");
                return;
            }

            StandardPack.Module.Run(WalkRoutine(seconds, run));
            addOutput($"OK: Walking forward for {seconds:F1}s (run={run})");
        }

        public static void PrintPlayerState(Action<string> addOutput)
        {
            if (!TryBuildPlayerState(out string details, out _))
            {
                addOutput(details);
                return;
            }

            addOutput($"OK: {details}");
        }

        public static void PrintSleepState(Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            ZNetView nview = player.m_nview;
            if (nview == null || !nview.IsValid())
            {
                addOutput("ERROR: Local player has no valid ZNetView");
                return;
            }

            ZDO zdo = nview.GetZDO();
            bool inBed = zdo.GetBool(ZDOVars.s_inBed);
            string timeDetails = BuildTimeDetails();
            addOutput($"OK: inBed={inBed}, playerInBed={player.InBed()}, playerSleeping={player.IsSleeping()}, attached={player.IsAttached()}, zdo={zdo.m_uid}, owner={zdo.GetOwner()}, {timeDetails}");
        }

        public static void SetInBedFlag(bool inBed, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            ZNetView nview = player.m_nview;
            if (nview == null || !nview.IsValid())
            {
                addOutput("ERROR: Local player has no valid ZNetView");
                return;
            }

            ZDO zdo = nview.GetZDO();
            bool before = zdo.GetBool(ZDOVars.s_inBed);
            zdo.Set(ZDOVars.s_inBed, inBed);
            addOutput($"OK: inBed before={before} after={zdo.GetBool(ZDOVars.s_inBed)}, playerInBed={player.InBed()}, playerSleeping={player.IsSleeping()}, zdo={zdo.m_uid}, owner={zdo.GetOwner()}, {BuildTimeDetails()}");
        }

        public static void ResendDestroyedZdo(string zdoIdText, float delaySeconds, Action<string> addOutput)
        {
            if (!TryParseZdoId(zdoIdText, out ZDOID zdoId))
            {
                addOutput("ERROR: Invalid ZDO id. Expected user:id.");
                return;
            }

            if (ZDOMan.instance == null || ZNet.instance == null || ZRoutedRpc.instance == null)
            {
                addOutput("ERROR: ZDO/ZNet systems are not available");
                return;
            }

            ZNetPeer serverPeer = ZNet.instance.GetServerPeer();
            if (serverPeer == null || serverPeer.m_rpc == null)
            {
                addOutput("ERROR: Server peer RPC is not available");
                return;
            }

            ZDO zdo = ZDOMan.instance.GetZDO(zdoId);
            if (zdo == null)
            {
                addOutput($"ERROR: ZDO {zdoId} is not loaded locally");
                return;
            }

            if (!zdo.IsOwner())
            {
                addOutput($"ERROR: Local client is not owner of ZDO {zdoId}; owner={zdo.GetOwner()}");
                return;
            }

            ushort ownerRevision = (ushort)(zdo.OwnerRevision + 1);
            uint dataRevision = zdo.DataRevision + 1U;
            long ownerPeerId = ZDOMan.GetSessionID();
            Vector3 position = zdo.GetPosition();
            int prefabHash = zdo.GetPrefab();
            ZPackage itemPayload = new();
            itemPayload.Write((ushort)0);
            itemPayload.Write(prefabHash);
            byte[] payloadBytes = itemPayload.GetArray();

            ZPackage destroyPackage = new();
            destroyPackage.Write(1);
            destroyPackage.Write(zdoId);
            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, "DestroyZDO", destroyPackage);
            ZDOMan.instance.DestroyZDO(zdo);

            if (valheimCLIPlugin.Instance == null)
            {
                addOutput("ERROR: valheimCLI plugin instance is not available");
                return;
            }

            StandardPack.Module.Run(ResendDestroyedZdoRoutine(
                serverPeer.m_rpc,
                zdoId,
                ownerRevision,
                dataRevision,
                ownerPeerId,
                position,
                payloadBytes,
                delaySeconds,
                addOutput));

            addOutput($"OK: queued destroyed ZDO resend zdo={zdoId}, prefabHash={prefabHash}, dataRevision={dataRevision}, delay={delaySeconds:F1}s");
        }

        private static IEnumerator ResendDestroyedZdoRoutine(
            ZRpc serverRpc,
            ZDOID zdoId,
            ushort ownerRevision,
            uint dataRevision,
            long ownerPeerId,
            Vector3 position,
            byte[] payloadBytes,
            float delaySeconds,
            Action<string> addOutput)
        {
            yield return new WaitForSeconds(delaySeconds);

            ZPackage zdoData = new();
            zdoData.Write(0);
            zdoData.Write(zdoId);
            zdoData.Write(ownerRevision);
            zdoData.Write(dataRevision);
            zdoData.Write(ownerPeerId);
            zdoData.Write(position);
            zdoData.Write(new ZPackage(payloadBytes));
            zdoData.Write(ZDOID.None);
            serverRpc.Invoke("ZDOData", zdoData);
            addOutput($"OK: resent destroyed ZDOData zdo={zdoId}, dataRevision={dataRevision}, ownerRevision={ownerRevision}");
        }

        public static void AttachBedAndSay(string message, bool direct, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            ZNetView nview = player.m_nview;
            if (nview == null || !nview.IsValid())
            {
                addOutput("ERROR: Local player has no valid ZNetView");
                return;
            }

            GameObject attachObject = new("valheimCLI_bed_attach_point");
            attachObject.transform.position = player.transform.position;
            attachObject.transform.rotation = player.transform.rotation;
            UnityEngine.Object.DontDestroyOnLoad(attachObject);

            player.AttachStart(
                attachObject.transform,
                null,
                hideWeapons: true,
                isBed: true,
                onShip: false,
                attachAnimation: "attach_bed",
                detachOffset: new Vector3(0f, 0.5f, 0f));

            if (direct)
            {
                nview.InvokeRPC(ZNetView.Everybody, "Say", (int)Talker.Type.Normal, UserInfo.GetLocalUser(), message);
            }
            else
            {
                Talker talker = player.GetComponent<Talker>();
                if (talker == null)
                {
                    addOutput("ERROR: Local player has no Talker component");
                    return;
                }

                talker.Say(Talker.Type.Normal, message);
            }

            ZDO zdo = nview.GetZDO();
            addOutput($"OK: bedSay message={message} direct={direct}, inBed={zdo.GetBool(ZDOVars.s_inBed)}, playerInBed={player.InBed()}, playerSleeping={player.IsSleeping()}, attached={player.IsAttached()}, zdo={zdo.m_uid}, owner={zdo.GetOwner()}, {BuildTimeDetails()}");
        }

        public static void SendForgedSayToZdo(ZDOID targetZdo, string message, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            ZNetView nview = player.m_nview;
            if (nview == null || !nview.IsValid())
            {
                addOutput("ERROR: Local player has no valid ZNetView");
                return;
            }

            if (targetZdo.IsNone())
            {
                addOutput("ERROR: Target ZDO cannot be none");
                return;
            }

            if (ZRoutedRpc.instance == null)
            {
                addOutput("ERROR: ZRoutedRpc is not available");
                return;
            }

            ZRoutedRpc.instance.InvokeRoutedRPC(
                ZRoutedRpc.Everybody,
                targetZdo,
                "Say",
                (int)Talker.Type.Normal,
                UserInfo.GetLocalUser(),
                message);

            ZDO senderZdo = nview.GetZDO();
            addOutput($"OK: forgedSay message={message}, targetZdo={targetZdo}, senderZdo={senderZdo.m_uid}, senderOwner={senderZdo.GetOwner()}");
        }

        private static bool TryParseZdoId(string value, out ZDOID zdoId)
        {
            zdoId = ZDOID.None;
            string[] parts = value.Split(':');
            if (parts.Length != 2)
            {
                return false;
            }

            if (!long.TryParse(parts[0], out long userId) || !uint.TryParse(parts[1], out uint id))
            {
                return false;
            }

            zdoId = new ZDOID(userId, id);
            return true;
        }

        private static string BuildTimeDetails()
        {
            if (ZNet.instance == null || EnvMan.instance == null)
            {
                return "time=unavailable";
            }

            double timeSeconds = ZNet.instance.GetTimeSeconds();
            return $"timeSeconds={timeSeconds:F2}, day={EnvMan.instance.GetDay(timeSeconds)}, dayFraction={EnvMan.instance.GetDayFraction():F3}, canSleep={EnvMan.CanSleep()}, isAfternoon={EnvMan.IsAfternoon()}, isNight={EnvMan.IsNight()}, isTimeSkipping={EnvMan.instance.IsTimeSkipping()}";
        }

        public static void ClearLocalInventory(Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            Inventory inventory = player.GetInventory();
            if (inventory == null)
            {
                addOutput("ERROR: Local player inventory is not available");
                return;
            }

            int before = inventory.NrOfItems();
            int extraBefore = CountExtraSlotsItems();

            player.UnequipAllItems();
            inventory.RemoveAll();
            player.ClearFood();

            int after = inventory.NrOfItems();
            int extraAfter = CountExtraSlotsItems();
            addOutput($"OK: cleared inventory before={before} after={after} extraSlotsBefore={extraBefore} extraSlotsAfter={extraAfter}");
        }

        public static void GiveItem(string itemPrefab, int count, int quality, Action<string> addOutput)
        {
            if (!TryGetLocalInventory(addOutput, out Inventory inventory))
            {
                return;
            }

            ItemDrop.ItemData item = inventory.AddItem(itemPrefab, count, quality, 0, 0L, "", true);
            if (item == null)
            {
                addOutput($"ERROR: Could not add item prefab '{itemPrefab}'");
                return;
            }

            item.m_durability = item.GetMaxDurability();
            addOutput($"OK: added item prefab={itemPrefab} name={item.m_shared.m_name} stack={item.m_stack} quality={item.m_quality}");
        }

        public static void EquipInventoryItem(string requestedName, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            // An equipped match is preferred, so a second copy of the item
            // in hand is never swapped in (see ItemSelection).
            List<ItemDrop.ItemData> items = player.GetInventory().GetAllItems();
            string requested = requestedName.Trim();
            List<ItemMatch> matches = items.Select(candidate => MatchItem(candidate, requested)).ToList();
            List<bool> equippedFlags = items.Select(candidate => player.IsItemEquiped(candidate)).ToList();
            int index = ItemSelection.Choose(matches, equippedFlags);
            if (index < 0)
            {
                addOutput($"ERROR: No inventory item matching '{requestedName}'");
                return;
            }

            ItemDrop.ItemData item = items[index];
            // Humanoid.EquipItem returns false for an item already equipped;
            // that is the state asked for, so it is reported, not toggled.
            bool already = equippedFlags[index];
            bool accepted = !already && player.EquipItem(item);
            addOutput($"{ItemSelection.ReplyPrefix(already, accepted)} prefab={GetItemPrefabName(item)} name={item.m_shared.m_name} type={item.m_shared.m_itemType} already={already}");
        }

        private static ItemMatch MatchItem(ItemDrop.ItemData item, string requested)
        {
            string prefabName = GetItemPrefabName(item);
            string token = item.m_shared.m_name;
            string display = Localization.instance.Localize(token);
            if (prefabName.Equals(requested, StringComparison.OrdinalIgnoreCase) ||
                token.Equals(requested, StringComparison.OrdinalIgnoreCase) ||
                display.Equals(requested, StringComparison.OrdinalIgnoreCase))
            {
                return ItemMatch.Exact;
            }
            if (prefabName.IndexOf(requested, StringComparison.OrdinalIgnoreCase) >= 0 ||
                token.IndexOf(requested, StringComparison.OrdinalIgnoreCase) >= 0 ||
                display.IndexOf(requested, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return ItemMatch.Partial;
            }
            return ItemMatch.None;
        }

        public static void ApplyMagicEffect(string requestedItemName, string effectType, string rarityName, float effectValue, Action<string> addOutput)
        {
            if (!TryGetLocalInventory(addOutput, out Inventory inventory))
            {
                return;
            }

            ItemDrop.ItemData? item = FindInventoryItem(inventory, requestedItemName);
            if (item == null)
            {
                addOutput($"ERROR: No inventory item matching '{requestedItemName}'");
                return;
            }

            if (!TryApplyEpicLootMagicEffect(item, effectType, rarityName, effectValue, out string details))
            {
                addOutput($"ERROR: {details}");
                return;
            }

            addOutput($"OK: applied magic effect item={GetItemPrefabName(item)} effect={effectType} rarity={rarityName} value={effectValue:F2} details={details}");
        }

        public static void SetupReloadOnKillClip(string crossbowPrefab, string boltPrefab, int boltCount, Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            Inventory inventory = player.GetInventory();
            if (inventory == null)
            {
                addOutput("ERROR: Local player inventory is not available");
                return;
            }

            ClearLocalInventory(addOutput);

            ItemDrop.ItemData crossbow = inventory.AddItem(crossbowPrefab, 1, 4, 0, 0L, "", true);
            if (crossbow == null)
            {
                addOutput($"ERROR: Could not add crossbow prefab '{crossbowPrefab}'");
                return;
            }

            crossbow.m_durability = crossbow.GetMaxDurability();
            if (!TryApplyEpicLootMagicEffect(crossbow, "ReloadOnKill", "Magic", 1f, out string magicDetails))
            {
                addOutput($"ERROR: Could not apply ReloadOnKill to {crossbowPrefab}: {magicDetails}");
                return;
            }

            ItemDrop.ItemData bolts = inventory.AddItem(boltPrefab, boltCount, 1, 0, 0L, "", true);
            if (bolts == null)
            {
                addOutput($"ERROR: Could not add bolt prefab '{boltPrefab}'");
                return;
            }

            string[] armorPrefabs = new[] { "HelmetCarapace", "ArmorCarapaceChest", "ArmorCarapaceLegs", "CapeFeather" };
            List<string> equippedArmor = new();
            foreach (string armorPrefab in armorPrefabs)
            {
                ItemDrop.ItemData armor = inventory.AddItem(armorPrefab, 1, 4, 0, 0L, "", true);
                if (armor == null)
                {
                    addOutput($"WARN: Could not add optional armor prefab '{armorPrefab}'");
                    continue;
                }

                armor.m_durability = armor.GetMaxDurability();
                if (player.EquipItem(armor))
                {
                    equippedArmor.Add(armorPrefab);
                }
            }

            bool ammoEquipped = player.EquipItem(bolts);
            bool crossbowEquipped = player.EquipItem(crossbow);
            addOutput($"OK: setup reload-on-kill clip crossbow={crossbowPrefab} bolts={boltPrefab} boltCount={boltCount} magic={magicDetails} crossbowEquipped={crossbowEquipped} ammoEquipped={ammoEquipped} armor={string.Join(",", equippedArmor)}");
            PrintWeaponState(addOutput);
        }

        public static void PrintWeaponState(Action<string> addOutput)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            ItemDrop.ItemData weapon = player.GetCurrentWeapon();
            ItemDrop.ItemData ammo = player.GetAmmoItem();
            string weaponText = weapon == null ? "none" : $"{GetItemPrefabName(weapon)}/{weapon.m_shared.m_name}";
            string ammoText = ammo == null ? "none" : $"{GetItemPrefabName(ammo)}/{ammo.m_shared.m_name} stack={ammo.m_stack}";
            bool requiresReload = weapon?.m_shared.m_attack.m_requiresReload ?? false;
            bool loaded = player.IsWeaponLoaded();
            addOutput($"OK: weapon={weaponText} ammo={ammoText} requiresReload={requiresReload} loaded={loaded} inAttack={player.InAttack()}");
        }

        public static void SetPlayerSafety(bool enabled, Action<string> addOutput, bool targetable = false)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return;
            }

            player.SetGodMode(enabled);
            player.SetGhostMode(enabled && !targetable); // Replicated to every peer that loads this pack (GhostReplication).
            // Debug mode (fly on Z, no-cost building on B) is set, never
            // toggled: the vanilla debugmode command flips it, so running that
            // blind is as likely to turn it off as on.
            Player.m_debugMode = enabled;
            // Debug mode's keys only work with cheats on, which the game starts
            // with off. Cheats are switched on here and never off: turning them
            // off could undo a devcommands the user ran on purpose. A client
            // joined to a dedicated server never has cheats in effect whatever
            // this flag says; cli_fly works there.
            if (enabled && !Terminal.m_cheat)
            {
                Terminal.m_cheat = true;
                Console.instance?.updateCommandList();
            }
            addOutput(PlayerModes.SafetyLine(enabled, player.InGodMode(), player.InGhostMode(), Player.m_debugMode, Terminal.m_cheat, GhostReplication.Replicated(player) == player.InGhostMode(), targetable));
        }

        private static bool TryGetLocalInventory(Action<string> addOutput, out Inventory inventory)
        {
            inventory = null!;
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                addOutput("ERROR: No local player found");
                return false;
            }

            inventory = player.GetInventory();
            if (inventory == null)
            {
                addOutput("ERROR: Local player inventory is not available");
                return false;
            }

            return true;
        }

        private static ItemDrop.ItemData? FindInventoryItem(Inventory inventory, string requestedName)
        {
            if (inventory == null)
            {
                return null;
            }

            string requested = requestedName.Trim();
            foreach (ItemDrop.ItemData item in inventory.GetAllItems())
            {
                string prefabName = GetItemPrefabName(item);
                if (prefabName.Equals(requested, StringComparison.OrdinalIgnoreCase) ||
                    item.m_shared.m_name.Equals(requested, StringComparison.OrdinalIgnoreCase) ||
                    Localization.instance.Localize(item.m_shared.m_name).Equals(requested, StringComparison.OrdinalIgnoreCase))
                {
                    return item;
                }
            }

            return inventory.GetAllItems()
                .FirstOrDefault(item => GetItemPrefabName(item).IndexOf(requested, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                        item.m_shared.m_name.IndexOf(requested, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                        Localization.instance.Localize(item.m_shared.m_name).IndexOf(requested, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static string GetItemPrefabName(ItemDrop.ItemData item)
        {
            return item?.m_dropPrefab != null ? item.m_dropPrefab.name : "unknown";
        }

        private static bool TryApplyEpicLootMagicEffect(ItemDrop.ItemData item, string effectType, string rarityName, float effectValue, out string details)
        {
            details = "";
            Assembly? epicLootAssembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(assembly => string.Equals(assembly.GetName().Name, "EpicLoot", StringComparison.OrdinalIgnoreCase));
            if (epicLootAssembly == null)
            {
                details = "EpicLoot assembly is not loaded";
                return false;
            }

            Type? magicItemType = epicLootAssembly.GetType("EpicLoot.MagicItem", throwOnError: false);
            Type? magicItemEffectType = epicLootAssembly.GetType("EpicLoot.MagicItemEffect", throwOnError: false);
            Type? rarityType = epicLootAssembly.GetType("EpicLoot.ItemRarity", throwOnError: false);
            Type? itemDataExtensionsType = epicLootAssembly.GetType("EpicLoot.ItemDataExtensions", throwOnError: false);
            if (magicItemType == null || magicItemEffectType == null || rarityType == null || itemDataExtensionsType == null)
            {
                details = "EpicLoot magic item runtime types were not found";
                return false;
            }

            MethodInfo? saveMagicItemMethod = itemDataExtensionsType.GetMethod("SaveMagicItem", BindingFlags.Public | BindingFlags.Static);
            if (saveMagicItemMethod == null)
            {
                details = "EpicLoot ItemDataExtensions.SaveMagicItem was not found";
                return false;
            }

            try
            {
                object magicItem = Activator.CreateInstance(magicItemType);
                object rarity = Enum.Parse(rarityType, rarityName, true);
                FieldInfo? rarityField = magicItemType.GetField("Rarity", BindingFlags.Public | BindingFlags.Instance);
                FieldInfo? effectsField = magicItemType.GetField("Effects", BindingFlags.Public | BindingFlags.Instance);
                if (rarityField == null || effectsField == null)
                {
                    details = "EpicLoot MagicItem fields were not found";
                    return false;
                }

                rarityField.SetValue(magicItem, rarity);
                object? effect = Activator.CreateInstance(magicItemEffectType, effectType, effectValue);
                if (effect == null)
                {
                    details = "Could not create EpicLoot MagicItemEffect";
                    return false;
                }

                if (effectsField.GetValue(magicItem) is not IList effects)
                {
                    details = "EpicLoot MagicItem effects list was not available";
                    return false;
                }

                effects.Add(effect);
                saveMagicItemMethod.Invoke(null, new object[] { item, magicItem });
                details = $"assembly={epicLootAssembly.GetName().Version}";
                return true;
            }
            catch (Exception ex)
            {
                Exception actual = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                details = $"{actual.GetType().Name}: {actual.Message}";
                return false;
            }
        }

        public static void CheckBirdDropSignal(Action<string> addOutput)
        {
            if (!TryBuildPlayerState(out string details, out PlayerStateSnapshot snapshot))
            {
                addOutput(details);
                return;
            }

            bool signal = snapshot.ValkyrieActive || snapshot.PlayerInIntro || snapshot.PlayerAttached || snapshot.PlayerDead || snapshot.HeightAboveGround > 50f;
            addOutput(signal
                ? $"OK: Bird drop signal detected ({details})"
                : $"ERROR: Bird drop signal not detected ({details})");
        }

        private static int CountExtraSlotsItems()
        {
            Type? apiType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("ExtraSlots.API", throwOnError: false))
                .FirstOrDefault(type => type != null);
            MethodInfo? method = apiType?.GetMethod("GetAllExtraSlotsItems", BindingFlags.Public | BindingFlags.Static);
            if (method == null)
            {
                return -1;
            }

            try
            {
                object? result = method.Invoke(null, Array.Empty<object>());
                if (result is not IEnumerable enumerable)
                {
                    return -1;
                }

                int count = 0;
                foreach (object value in enumerable)
                {
                    if (value is ItemDrop.ItemData)
                    {
                        count++;
                    }
                }

                return count;
            }
            catch
            {
                return -1;
            }
        }

        private static void CheckIntroComplete(Action<string> addOutput)
        {
            Game game = Game.instance;
            Player player = Player.m_localPlayer;
            if (game == null)
            {
                addOutput("ERROR: Game instance is not available");
                return;
            }

            PlayerProfile profile = game.GetPlayerProfile();
            if (profile == null)
            {
                addOutput("ERROR: Player profile is not available");
                return;
            }

            if (player == null)
            {
                addOutput("ERROR: Local player is not available");
                return;
            }

            bool profileFirstSpawn = profile.m_firstSpawn;
            bool gameFirstSpawn = GetBoolField(GameFirstSpawnField, game, fallback: false);
            bool gameInIntro = GetBoolField(GameInIntroField, game, fallback: false);
            bool requestRespawn = GetBoolField(GameRequestRespawnField, game, fallback: game.WaitingForRespawn());
            bool playerInIntro = player.InIntro();
            bool playerDead = player.IsDead();
            bool playerAttached = player.IsAttached();
            float health = player.GetHealth();
            Vector3 position = player.transform.position;

            string details = $"profileFirstSpawn={profileFirstSpawn}, gameFirstSpawn={gameFirstSpawn}, gameInIntro={gameInIntro}, requestRespawn={requestRespawn}, playerInIntro={playerInIntro}, playerDead={playerDead}, playerAttached={playerAttached}, health={health:F1}, position={position.x:F1},{position.y:F1},{position.z:F1}";
            bool introCleared = !profileFirstSpawn && !gameFirstSpawn && !gameInIntro && !requestRespawn && !playerInIntro && !playerDead && !playerAttached && health > 0f;

            addOutput(introCleared
                ? $"OK: Intro complete ({details})"
                : $"ERROR: Intro state not cleared ({details})");
        }

        public static void StartDedicatedServerJoin(string host, int port, Action<string> addOutput)
        {
            FejdStartup fejd = FejdStartup.instance;
            if (fejd == null)
            {
                addOutput("ERROR: Main menu is not available");
                return;
            }

            if (!TrySelectCurrentProfile(fejd, out string profileDescription, out string profileError))
            {
                addOutput(profileError);
                return;
            }

            ServerJoinDataDedicated dedicated = new ServerJoinDataDedicated(host, (ushort)port);
            ServerJoinData joinData = new ServerJoinData(dedicated);

            fejd.SetServerToJoin(joinData);
            fejd.JoinServer();
            addOutput($"OK: Dedicated server join started for {dedicated} using {profileDescription}");
        }

        public static void StartSteamUserJoin(ulong steamId, string? password, Action<string> addOutput)
        {
            FejdStartup fejd = FejdStartup.instance;
            if (fejd == null)
            {
                addOutput("ERROR: Main menu is not available");
                return;
            }

            if (!TrySelectCurrentProfile(fejd, out string profileDescription, out string profileError))
            {
                addOutput(profileError);
                return;
            }

            ServerJoinDataSteamUser steamUser = new ServerJoinDataSteamUser(steamId);
            if (!steamUser.IsValid)
            {
                addOutput($"ERROR: Invalid Steam user ID '{steamId}'");
                return;
            }

            ApplyJoinPassword(password);

            ServerJoinData joinData = new ServerJoinData(steamUser);
            fejd.SetServerToJoin(joinData);
            fejd.JoinServer();
            addOutput($"OK: Steam user join started for {steamId} using {profileDescription}");
        }

        public static void StartPlayFabUserJoin(string remotePlayerId, string? password, Action<string> addOutput)
        {
            if (string.IsNullOrWhiteSpace(remotePlayerId))
            {
                addOutput("ERROR: PlayFab remote player ID is required");
                return;
            }

            FejdStartup fejd = FejdStartup.instance;
            if (fejd == null)
            {
                addOutput("ERROR: Main menu is not available");
                return;
            }

            if (!TrySelectCurrentProfile(fejd, out string profileDescription, out string profileError))
            {
                addOutput(profileError);
                return;
            }

            ApplyJoinPassword(password);

            string normalizedRemotePlayerId = remotePlayerId.Trim();
            ServerJoinDataPlayFabUser playFabUser = new ServerJoinDataPlayFabUser(normalizedRemotePlayerId);
            ServerJoinData joinData = new ServerJoinData(playFabUser);
            fejd.SetServerToJoin(joinData);
            fejd.JoinServer();
            addOutput($"OK: PlayFab user join started for {normalizedRemotePlayerId} using {profileDescription}");
        }

        public static void StartLocalWorld(string worldName, Action<string> addOutput)
        {
            if (!ValidateWorldName(worldName, out string validationError))
            {
                addOutput(validationError);
                return;
            }

            FejdStartup fejd = FejdStartup.instance;
            if (fejd == null)
            {
                addOutput("ERROR: Main menu is not available");
                return;
            }

            if (!TrySelectCurrentProfile(fejd, out string profileDescription, out string profileError))
            {
                addOutput(profileError);
                return;
            }

            World world = World.GetCreateWorld(worldName, FileHelpers.FileSource.Local);
            world.m_fileSource = FileHelpers.FileSource.Local;
            WorldField?.SetValue(fejd, world);
            SaveSystem.InvalidateCache();

            addOutput($"OK: Starting local world '{world.m_name}' using {profileDescription}");
            fejd.OnWorldStart();
        }

        public static void StartHostedWorld(string worldName, bool publicServer, bool crossplay, string? password, Action<string> addOutput)
        {
            if (!ValidateWorldName(worldName, out string validationError))
            {
                addOutput(validationError);
                return;
            }

            FejdStartup fejd = FejdStartup.instance;
            if (fejd == null)
            {
                addOutput("ERROR: Main menu is not available");
                return;
            }

            if (!TrySelectCurrentProfile(fejd, out string profileDescription, out string profileError))
            {
                addOutput(profileError);
                return;
            }

            World world = World.GetCreateWorld(worldName, FileHelpers.FileSource.Local);
            world.m_fileSource = FileHelpers.FileSource.Local;
            WorldField?.SetValue(fejd, world);
            SaveSystem.InvalidateCache();

            string normalizedPassword = password ?? "";
            if (fejd.m_openServerToggle != null)
            {
                fejd.m_openServerToggle.isOn = true;
            }

            if (fejd.m_publicServerToggle != null)
            {
                fejd.m_publicServerToggle.isOn = publicServer;
            }

            if (fejd.m_crossplayServerToggle != null)
            {
                fejd.m_crossplayServerToggle.isOn = crossplay;
            }

            if (fejd.m_serverPassword != null)
            {
                fejd.m_serverPassword.text = normalizedPassword;
            }

            string backend = crossplay ? OnlineBackendType.PlayFab.ToString() : OnlineBackendType.Steamworks.ToString();
            addOutput($"OK: Starting hosted world '{world.m_name}' using {profileDescription}; open=true, public={publicServer}, crossplay={crossplay}, backend={backend}, passwordSet={!string.IsNullOrEmpty(normalizedPassword)}");
            fejd.OnWorldStart();
        }

        public static void LogoutSave(Action<string> addOutput)
        {
            Game game = Game.instance;
            if (game == null)
            {
                addOutput("ERROR: Game instance is not available");
                return;
            }

            if (game.IsShuttingDown())
            {
                addOutput("OK: Logout is already in progress");
                return;
            }

            addOutput("OK: Logging out with save");
            game.Logout(save: true, changeToStartScene: true);
        }

        private static bool TrySelectCurrentProfile(FejdStartup fejd, out string profileDescription, out string error)
        {
            profileDescription = "";
            error = "";

            List<PlayerProfile>? profiles = ProfilesField?.GetValue(fejd) as List<PlayerProfile>;
            if (profiles == null || profiles.Count == 0)
            {
                profiles = SaveSystem.GetAllPlayerProfiles();
                ProfilesField?.SetValue(fejd, profiles);
            }

            if (profiles == null || profiles.Count == 0)
            {
                error = "ERROR: No local character profile is available";
                return false;
            }

            int profileIndex = 0;
            object? rawIndex = ProfileIndexField?.GetValue(fejd);
            if (rawIndex is int index && index >= 0 && index < profiles.Count)
            {
                profileIndex = index;
            }
            else
            {
                string selectedFilename = PlatformPrefs.GetString("profile", "");
                if (!string.IsNullOrWhiteSpace(selectedFilename))
                {
                    int selectedIndex = profiles.FindIndex(profile => profile.GetFilename() == selectedFilename);
                    if (selectedIndex >= 0)
                    {
                        profileIndex = selectedIndex;
                    }
                }
            }

            PlayerProfile profile = profiles[profileIndex];
            PlatformPrefs.SetString("profile", profile.GetFilename());
            Game.SetProfile(profile.GetFilename(), profile.m_fileSource);
            profileDescription = $"character '{profile.GetName()}' ({profile.GetFilename()}, {profile.m_fileSource})";
            return true;
        }

        private static void PrintConnectionStatus(Action<string> addOutput)
        {
            ZNet.ConnectionStatus status = ZNet.GetConnectionStatus();
            string server = ZNet.GetServerString();
            GameState state = DetectCurrentState();
            addOutput($"OK: connectionStatus={status}, gameState={GameStateTracker.StateToString(state)}, server={server}");
        }

        public static void PrintMultiplayerIdentity(Action<string> addOutput)
        {
            string steamId = TryGetSteamId();
            string playFabLoginState = GetPlayFabLoginState();
            string playFabId = TryGetPlayFabId();
            GameState state = DetectCurrentState();
            ZNet.ConnectionStatus status = ZNet.GetConnectionStatus();
            bool isServer = ZNet.instance != null && ZNet.instance.IsServer();
            bool isOpenServer = ZNet.instance != null && ZNet.IsOpenServer();
            string server = ZNet.GetServerString();

            addOutput($"OK: steamId={steamId}, playFabLoginState={playFabLoginState}, playFabId={playFabId}, backend={ZNet.m_onlineBackend}, gameState={GameStateTracker.StateToString(state)}, connectionStatus={status}, isServer={isServer}, isOpenServer={isOpenServer}, server={server}");
        }

        private static void OpenMap(Action<string> addOutput)
        {
            if (Minimap.instance == null)
            {
                addOutput("ERROR: Minimap is not available");
                return;
            }

            Minimap.instance.SetMapMode(Minimap.MapMode.Large);
            addOutput("OK: Large map opened");
        }

        private static void SetMapZoom(float zoom, Action<string> addOutput)
        {
            if (Minimap.instance == null)
            {
                addOutput("ERROR: Minimap is not available");
                return;
            }

            if (MinimapLargeZoomField == null)
            {
                addOutput("ERROR: Minimap zoom field is not available");
                return;
            }

            float clampedZoom = Mathf.Clamp(zoom, Minimap.instance.m_minZoom, Minimap.instance.m_maxZoom);
            Minimap.instance.SetMapMode(Minimap.MapMode.Large);
            MinimapLargeZoomField.SetValue(Minimap.instance, clampedZoom);
            addOutput($"OK: Large map zoom set to {clampedZoom:0.###}");
        }

        private static void CenterMap(float x, float z, Action<string> addOutput)
        {
            if (Minimap.instance == null)
            {
                addOutput("ERROR: Minimap is not available");
                return;
            }

            if (Player.m_localPlayer == null)
            {
                addOutput("ERROR: Local player is not available");
                return;
            }

            Vector3 point = new Vector3(x, Player.m_localPlayer.transform.position.y, z);
            Minimap.instance.ShowPointOnMap(point);
            addOutput($"OK: Large map centered on {x:0.#}, {z:0.#}");
        }

        private static void ExploreMap(Action<string> addOutput)
        {
            if (Minimap.instance == null)
            {
                addOutput("ERROR: Minimap is not available");
                return;
            }

            Minimap.instance.ExploreAll();
            Minimap.instance.SetMapMode(Minimap.MapMode.Large);
            addOutput("OK: Full minimap explored");
        }

        private static void SaveBetterContinentsScreenshot(int resolution, string? path, Action<string> addOutput)
        {
            if (Minimap.instance == null)
            {
                addOutput("ERROR: Minimap is not available");
                return;
            }

            Type? gameUtilsType = Type.GetType("BetterContinents.GameUtils, BetterContinents");
            MethodInfo? saveMinimapMethod = gameUtilsType?.GetMethod("SaveMinimap", BindingFlags.Public | BindingFlags.Static);
            if (saveMinimapMethod == null)
            {
                addOutput("ERROR: Better Continents SaveMinimap method is not available");
                return;
            }

            string outputPath = string.IsNullOrEmpty(path) ? BuildBetterContinentsScreenshotPath() : path!;
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath) ?? ".");
            saveMinimapMethod.Invoke(null, new object[] { outputPath, resolution });
            addOutput($"OK: Better Continents minimap screenshot queued path={outputPath} size={resolution}x{resolution}");
        }

        public static string ResolveScreenshotPathPublic(string name) => ResolveScreenshotPath(name);

        private static string ResolveScreenshotPath(string name)
        {
            if (!name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                name += ".png";
            }

            if (Path.IsPathRooted(name))
            {
                return name;
            }

            string worldName = WorldGenerator.instance != null && WorldGenerator.instance.m_world != null
                ? WorldGenerator.instance.m_world.m_name
                : "no-world";
            return Path.Combine(Utils.GetSaveDataPath(FileHelpers.FileSource.Local), "valheimCLI", "screenshots", worldName, name);
        }

        private static string BuildBetterContinentsScreenshotPath()
        {
            return BuildMapExportPath(".png");
        }

        private static void SaveBiomeMap(int resolution, string? path, float radius, Action<string> addOutput)
        {
            if (WorldGenerator.instance == null)
            {
                addOutput("ERROR: WorldGenerator is not available");
                return;
            }

            string outputPath = string.IsNullOrEmpty(path) ? BuildBiomeMapPath() : path!;
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath) ?? ".");

            Texture2D texture = new Texture2D(resolution, resolution, TextureFormat.RGBA32, false, true);
            Color32[] pixels = new Color32[resolution * resolution];
            float maxDistanceSquared = radius * radius;
            float denominator = resolution > 1 ? resolution - 1 : 1;

            for (int y = 0; y < resolution; y++)
            {
                float z = Mathf.Lerp(-radius, radius, y / denominator);
                int rowOffset = y * resolution;
                for (int x = 0; x < resolution; x++)
                {
                    float worldX = Mathf.Lerp(-radius, radius, x / denominator);
                    if (worldX * worldX + z * z > maxDistanceSquared)
                    {
                        pixels[rowOffset + x] = BiomeColor(Heightmap.Biome.None);
                        continue;
                    }

                    Heightmap.Biome biome = WorldGenerator.instance.GetBiome(worldX, z);
                    pixels[rowOffset + x] = BiomeColor(biome);
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            File.WriteAllBytes(outputPath, texture.EncodeToPNG());
            UnityEngine.Object.Destroy(texture);
            addOutput($"OK: Biome map exported path={outputPath} size={resolution}x{resolution} radius={radius:0.#}");
        }

        private static Color32 BiomeColor(Heightmap.Biome biome)
        {
            switch (biome)
            {
                case Heightmap.Biome.Ocean:
                    return new Color32(0x00, 0x00, 0xFF, 0xFF);
                case Heightmap.Biome.Meadows:
                    return new Color32(0x00, 0xFF, 0x00, 0xFF);
                case Heightmap.Biome.BlackForest:
                    return new Color32(0x00, 0x7F, 0x00, 0xFF);
                case Heightmap.Biome.Swamp:
                    return new Color32(0x7F, 0x7F, 0x00, 0xFF);
                case Heightmap.Biome.Mountain:
                    return new Color32(0xFF, 0xFF, 0xFF, 0xFF);
                case Heightmap.Biome.Plains:
                    return new Color32(0xFF, 0xFF, 0x00, 0xFF);
                case Heightmap.Biome.Mistlands:
                    return new Color32(0x7F, 0x7F, 0x7F, 0xFF);
                case Heightmap.Biome.DeepNorth:
                    return new Color32(0x00, 0xFF, 0xFF, 0xFF);
                case Heightmap.Biome.AshLands:
                    return new Color32(0xFF, 0x00, 0x00, 0xFF);
                default:
                    return new Color32(0x00, 0x00, 0x00, 0xFF);
            }
        }

        private static string BuildBiomeMapPath()
        {
            return BuildMapExportPath("-biomemap.png");
        }

        private static string BuildMapExportPath(string suffix)
        {
            string worldName = WorldGenerator.instance != null && WorldGenerator.instance.m_world != null
                ? WorldGenerator.instance.m_world.m_name
                : "unknown-world";
            string screenshotDir = Path.Combine(
                Utils.GetSaveDataPath(FileHelpers.FileSource.Local),
                "BetterContinents",
                worldName);
            string filename = DateTime.Now.ToString("yyyy-dd-M-HH-mm-ss") + suffix;
            return Path.Combine(screenshotDir, filename);
        }

        private static GameState DetectCurrentState()
        {
            if (FejdStartup.instance != null && Game.instance == null)
            {
                return GameState.MainMenu;
            }

            if (Game.instance != null)
            {
                if (GameStateTracker.IsZNetConnecting())
                {
                    return GameState.Loading;
                }

                return Player.m_localPlayer != null ? GameState.InWorld : GameState.InWorldNoPlayer;
            }

            if (GameStateTracker.IsZNetConnecting())
            {
                return GameState.Loading;
            }

            return GameState.Unknown;
        }

        public static bool TryParseHostPort(string address, out string host, out int port)
        {
            const int defaultPort = 2456;
            host = address.Trim();
            port = defaultPort;

            int separator = host.LastIndexOf(':');
            if (separator >= 0)
            {
                string portPart = host.Substring(separator + 1);
                if (!int.TryParse(portPart, out port) || port <= 0 || port > 65535)
                {
                    host = "";
                    return false;
                }

                host = host.Substring(0, separator);
            }

            return !string.IsNullOrWhiteSpace(host);
        }

        public static bool TryParseHostedWorldOptions(string[] parts, int worldNameIndex, out string worldName, out bool publicServer, out bool crossplay, out string? password, out string error)
        {
            worldName = "";
            publicServer = false;
            crossplay = false;
            password = null;
            error = "";

            if (parts.Length <= worldNameIndex)
            {
                error = "Usage: cli_start_host_world <worldName> [--password <password>] [--public true|false] [--crossplay true|false]";
                return false;
            }

            worldName = parts[worldNameIndex];

            for (int i = worldNameIndex + 1; i < parts.Length; i++)
            {
                string option = parts[i];
                if (TryReadOptionValue(option, "--password", out string inlinePassword))
                {
                    password = inlinePassword;
                    continue;
                }

                if (option.Equals("--password", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 >= parts.Length)
                    {
                        error = "ERROR: --password requires a value";
                        return false;
                    }

                    password = parts[++i];
                    continue;
                }

                if (TryReadOptionValue(option, "--public", out string inlinePublic))
                {
                    if (!TryParseBooleanOption(inlinePublic, out publicServer))
                    {
                        error = $"ERROR: Invalid --public value '{inlinePublic}'";
                        return false;
                    }

                    continue;
                }

                if (option.Equals("--public", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 >= parts.Length || !TryParseBooleanOption(parts[i + 1], out publicServer))
                    {
                        error = "ERROR: --public requires true or false";
                        return false;
                    }

                    i++;
                    continue;
                }

                if (TryReadOptionValue(option, "--crossplay", out string inlineCrossplay))
                {
                    if (!TryParseBooleanOption(inlineCrossplay, out crossplay))
                    {
                        error = $"ERROR: Invalid --crossplay value '{inlineCrossplay}'";
                        return false;
                    }

                    continue;
                }

                if (option.Equals("--crossplay", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 >= parts.Length || !TryParseBooleanOption(parts[i + 1], out crossplay))
                    {
                        error = "ERROR: --crossplay requires true or false";
                        return false;
                    }

                    i++;
                    continue;
                }

                error = $"ERROR: Unknown option '{option}'";
                return false;
            }

            return true;
        }

        private static bool TryReadOptionValue(string option, string name, out string value)
        {
            string prefix = name + "=";
            if (option.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                value = option.Substring(prefix.Length);
                return true;
            }

            value = "";
            return false;
        }

        private static bool TryParseBooleanOption(string value, out bool result)
        {
            if (bool.TryParse(value, out result))
            {
                return true;
            }

            if (value.Equals("1", StringComparison.OrdinalIgnoreCase) ||
                value.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
                value.Equals("on", StringComparison.OrdinalIgnoreCase))
            {
                result = true;
                return true;
            }

            if (value.Equals("0", StringComparison.OrdinalIgnoreCase) ||
                value.Equals("no", StringComparison.OrdinalIgnoreCase) ||
                value.Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                result = false;
                return true;
            }

            return false;
        }

        /// <summary>
        /// A world with a seed the caller chose. The game's own dialog is the
        /// only other way to set one, so a seed named in a bug report cannot
        /// otherwise be reproduced from a script.
        /// </summary>
        public static void CreateWorldWithSeed(string worldName, string seed, bool overwrite, Action<string> addOutput)
        {
            bool atMenu = FejdStartup.instance != null && ZNet.instance == null;
            if (!WorldFixturePolicy.CanCreate(atMenu, false, false, true, out string contextError))
            {
                addOutput("ERROR: " + contextError);
                return;
            }
            if (!ValidateWorldName(worldName, out string validationError))
            {
                addOutput(validationError);
                return;
            }

            if (string.IsNullOrWhiteSpace(seed))
            {
                addOutput("ERROR: Seed must not be empty");
                return;
            }

            List<World> existing = SaveSystem.GetWorldList();
            World? already = existing.Find(candidate => string.Equals(candidate.m_name, worldName, StringComparison.OrdinalIgnoreCase));
            if (!WorldFixturePolicy.CanCreate(true, already != null, overwrite,
                    already == null || already.m_fileSource == FileHelpers.FileSource.Local, out string refusal))
            {
                addOutput("ERROR: " + refusal);
                return;
            }

            if (already != null)
            {
                World.RemoveWorld(already.m_name, already.m_fileSource);
                SaveSystem.InvalidateCache();
            }

            World world = new World(worldName, seed);
            world.m_fileSource = FileHelpers.FileSource.Local;
            // Valheim 1.0 renamed this: the world's .fwl is "FWL data" now.
            world.SaveWorldFWLData(DateTime.Now);
            SaveSystem.InvalidateCache();

            World? saved = SaveSystem.GetWorldList().Find(candidate => candidate.m_name == worldName
                && candidate.m_fileSource == FileHelpers.FileSource.Local);
            if (saved == null || saved.m_seedName != seed || saved.m_uid != world.m_uid)
            {
                addOutput("ERROR: saved world metadata did not verify; inspect the game log");
                return;
            }
            addOutput($"OK: WORLD_CREATED name={world.m_name} seedName={world.m_seedName} seed={world.m_seed} uid={world.m_uid} worldGenVersion={world.m_worldGenVersion}");
        }

        private static bool ValidateWorldName(string worldName, out string error)
        {
            error = "";
            if (worldName.Length < 3)
            {
                error = "ERROR: World name must be at least 3 characters";
                return false;
            }

            if (worldName.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
            {
                error = "ERROR: World name contains invalid filename characters";
                return false;
            }

            return true;
        }

        private static void ApplyJoinPassword(string? password)
        {
            SetServerPassword(password ?? "");
        }

        private static string TryGetSteamId()
        {
            try
            {
                Assembly? steamAssembly = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(assembly => assembly.GetType("Steamworks.SteamUser", throwOnError: false) != null);
                Type? steamUserType = steamAssembly?.GetType("Steamworks.SteamUser", throwOnError: false);
                MethodInfo? getSteamId = steamUserType?.GetMethod("GetSteamID", BindingFlags.Static | BindingFlags.Public);
                object? steamId = getSteamId?.Invoke(null, null);
                return steamId?.ToString() ?? "unavailable";
            }
            catch (Exception ex)
            {
                return $"unavailable({ex.GetType().Name})";
            }
        }

        private static string GetPlayFabLoginState()
        {
            try
            {
                return PlayFabManager.CurrentLoginState.ToString();
            }
            catch (Exception ex)
            {
                return $"unavailable({ex.GetType().Name})";
            }
        }

        private static string TryGetPlayFabId()
        {
            try
            {
                object? manager = PlayFabManager.instance;
                if (manager == null)
                {
                    return "unavailable";
                }

                PropertyInfo? entityProperty = manager.GetType().GetProperty("Entity", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                object? entity = entityProperty?.GetValue(manager);
                if (entity == null)
                {
                    return "unavailable";
                }

                PropertyInfo? idProperty = entity.GetType().GetProperty("Id", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                object? id = idProperty?.GetValue(entity);
                return id?.ToString() ?? "unavailable";
            }
            catch (Exception ex)
            {
                return $"unavailable({ex.GetType().Name})";
            }
        }

        private static bool GetBoolField(FieldInfo? field, object instance, bool fallback)
        {
            if (field == null)
            {
                return fallback;
            }

            object? value = field.GetValue(instance);
            return value is bool boolValue ? boolValue : fallback;
        }

        private static bool PickableMatches(Pickable pickable, string requested)
        {
            return NameMatches(requested, pickable.name, GetPickableName(pickable), pickable.m_itemPrefab != null ? pickable.m_itemPrefab.name : "");
        }

        private static bool PickableItemMatches(PickableItem pickableItem, string requested)
        {
            return NameMatches(requested, pickableItem.name, GetPickableItemName(pickableItem));
        }

        private static bool CharacterMatches(Character character, string requested)
        {
            return NameMatches(requested, character.name, GetCharacterName(character));
        }

        private static string GetCharacterName(Character character)
        {
            try
            {
                return character.GetHoverName();
            }
            catch
            {
                return character.name;
            }
        }

        private static string GetPickableName(Pickable pickable)
        {
            try
            {
                return pickable.GetHoverName();
            }
            catch
            {
                return pickable.m_itemPrefab != null ? pickable.m_itemPrefab.name : pickable.name;
            }
        }

        private static string GetPickableItemName(PickableItem pickableItem)
        {
            try
            {
                return pickableItem.GetHoverName();
            }
            catch
            {
                return pickableItem.name;
            }
        }

        private static bool NameMatches(string requested, params string[] candidates)
        {
            string needle = NormalizeName(requested);
            return candidates.Any(candidate =>
            {
                string normalized = NormalizeName(candidate);
                return normalized.Contains(needle) || needle.Contains(normalized);
            });
        }

        private static string NormalizeName(string value)
        {
            return value
                .ToLowerInvariant()
                .Replace("(clone)", "")
                .Replace("$item_", "")
                .Replace("pickable_", "")
                .Replace("_", "")
                .Replace(" ", "")
                .Trim()
                ;
        }

        private static string? FindDictionaryKey(object? dictionary, string requested)
        {
            if (dictionary is not IDictionary entries)
            {
                return null;
            }

            foreach (object key in entries.Keys)
            {
                string? text = key?.ToString();
                if (text != null && text.Equals(requested, StringComparison.OrdinalIgnoreCase))
                {
                    return text;
                }
            }

            return null;
        }

        private static string ResolvePrefabName(string requestedName, ZNetScene znetScene)
        {
            GameObject exact = znetScene.GetPrefab(requestedName);
            if (exact != null)
            {
                return requestedName;
            }

            foreach (string prefabName in znetScene.GetPrefabNames())
            {
                if (prefabName.Equals(requestedName, StringComparison.OrdinalIgnoreCase))
                {
                    return prefabName;
                }
            }

            return requestedName;
        }

        private static void FreezeCharacter(GameObject gameObject, Vector3 position, Quaternion rotation)
        {
            Character character = gameObject.GetComponent<Character>();
            if (character != null)
            {
                character.SetMoveDir(Vector3.zero);
            }

            BaseAI baseAI = gameObject.GetComponent<BaseAI>();
            if (baseAI != null)
            {
                baseAI.SetHuntPlayer(false);
                baseAI.StopMoving();
                baseAI.enabled = false;
            }

            ZNetView nview = gameObject.GetComponent<ZNetView>();
            if (nview != null && nview.IsValid())
            {
                ZDO zdo = nview.GetZDO();
                zdo.Set(ZDOVars.s_huntPlayer, false);
                zdo.Set(ZDOVars.s_alert, false);
            }

            FrozenCharacterAnchor anchor = gameObject.GetComponent<FrozenCharacterAnchor>();
            if (anchor == null)
            {
                anchor = gameObject.AddComponent<FrozenCharacterAnchor>();
            }

            anchor.Initialize(position, rotation);
        }

        private static IEnumerator FireCurrentWeaponRoutine(float holdSeconds, float waitLoadedSeconds)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                yield break;
            }

            ItemDrop.ItemData weapon = player.GetCurrentWeapon();
            if (weapon == null)
            {
                yield break;
            }

            float loadTimeout = Time.time + waitLoadedSeconds;
            if (weapon.m_shared.m_attack.m_requiresReload && !player.IsWeaponLoaded())
            {
                player.QueueReloadAction();
            }

            while (weapon.m_shared.m_attack.m_requiresReload && !player.IsWeaponLoaded() && Time.time < loadTimeout)
            {
                yield return new WaitForFixedUpdate();

                if (player.GetCurrentWeapon() != weapon)
                {
                    yield break;
                }
            }

            if (weapon.m_shared.m_attack.m_requiresReload && !player.IsWeaponLoaded())
            {
                yield break;
            }

            player.AttackTowardsPlayerLookDir = true;
            player.FaceLookDirection();

            if (weapon.m_shared.m_attack.m_bowDraw)
            {
                // Bows fire on attackHold release with the accumulated draw percentage
                // (Player.UpdateAttackBowDraw). Calling StartAttack directly fires at 0%
                // draw, which spawns the projectile at minimum velocity. Drive the draw
                // through SetControls until fully drawn, then release. The vanilla
                // PlayerController writes SetControls from real input every FixedUpdate
                // and must be disabled while the scripted draw runs.
                PlayerController controller = player.GetComponent<PlayerController>();
                bool controllerWasEnabled = controller != null && controller.enabled;
                if (controller != null)
                {
                    controller.enabled = false;
                }

                float drawTimeout = Time.time + Mathf.Max(holdSeconds, 6f);
                while (player.GetAttackDrawPercentage() < 1f && Time.time < drawTimeout)
                {
                    player.FaceLookDirection();
                    player.SetControls(Vector3.zero, false, true, false, false, false, false, false, false, false, false);
                    yield return new WaitForFixedUpdate();

                    if (Player.m_localPlayer != player || player.GetCurrentWeapon() != weapon)
                    {
                        if (controller != null)
                        {
                            controller.enabled = controllerWasEnabled;
                        }
                        yield break;
                    }
                }

                // Release: attackHold going false triggers StartAttack with the full draw.
                player.SetControls(Vector3.zero, false, false, false, false, false, false, false, false, false, false);
                yield return new WaitForFixedUpdate();

                // The projectile spawns on a later animation event that samples the look
                // direction at that moment — hold the aim for a few more ticks.
                for (int i = 0; i < 20; i++)
                {
                    player.FaceLookDirection();
                    yield return new WaitForFixedUpdate();
                }

                if (controller != null)
                {
                    controller.enabled = controllerWasEnabled;
                }
                yield break;
            }

            if (!player.StartAttack(null, false))
            {
                yield break;
            }

            float endTime = Time.time + holdSeconds;
            while (Time.time < endTime)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        private static IEnumerator HoldAttackRoutine(float seconds)
        {
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                yield break;
            }

            // Melee combo chains advance when the attack input is held, exactly like a
            // player holding the mouse button. The vanilla PlayerController overwrites
            // SetControls from real input every FixedUpdate and must be disabled while
            // the scripted hold runs (same pattern as the bow draw path above).
            PlayerController controller = player.GetComponent<PlayerController>();
            bool controllerWasEnabled = controller != null && controller.enabled;
            if (controller != null)
            {
                controller.enabled = false;
            }

            player.AttackTowardsPlayerLookDir = true;

            float end = Time.time + seconds;
            bool first = true;
            while (Time.time < end)
            {
                if (Player.m_localPlayer != player)
                {
                    break;
                }

                player.FaceLookDirection();
                player.SetControls(Vector3.zero, first, true, false, false, false, false, false, false, false, false);
                first = false;
                yield return new WaitForFixedUpdate();
            }

            if (Player.m_localPlayer == player)
            {
                player.SetControls(Vector3.zero, false, false, false, false, false, false, false, false, false, false);
            }

            if (controller != null)
            {
                controller.enabled = controllerWasEnabled;
            }
        }

        private static IEnumerator WalkRoutine(float seconds, bool run)
        {
            float end = Time.time + seconds;
            while (Time.time < end)
            {
                Player player = Player.m_localPlayer;
                if (player == null)
                {
                    yield break;
                }

                player.SetControls(Vector3.forward, false, false, false, false, false, false, false, false, run, false);
                yield return null;
            }

            Player finalPlayer = Player.m_localPlayer;
            if (finalPlayer != null)
            {
                finalPlayer.SetControls(Vector3.zero, false, false, false, false, false, false, false, false, false, false);
            }
        }

        private static bool TryBuildPlayerState(out string details, out PlayerStateSnapshot snapshot)
        {
            snapshot = default;
            Player player = Player.m_localPlayer;
            if (player == null)
            {
                details = "ERROR: No local player found";
                return false;
            }

            Vector3 position = player.transform.position;
            float groundHeight = 0f;
            bool hasGround = ZoneSystem.instance != null && ZoneSystem.instance.GetGroundHeight(position, out groundHeight);
            float heightAboveGround = hasGround ? position.y - groundHeight : 0f;
            string deathlinkChoice = "";
            player.TryGetUniqueKeyValue("DL_DeathChoice", out deathlinkChoice);

            snapshot = new PlayerStateSnapshot
            {
                PlayerInIntro = player.InIntro(),
                PlayerAttached = player.IsAttached(),
                PlayerDead = player.IsDead(),
                ValkyrieActive = Valkyrie.m_instance != null,
                HeightAboveGround = heightAboveGround
            };

            details = $"position={position.x:F1},{position.y:F1},{position.z:F1}, heightAboveGround={heightAboveGround:F1}, health={player.GetHealth():F1}, playerTeleporting={player.IsTeleporting()}, playerInIntro={snapshot.PlayerInIntro}, playerAttached={snapshot.PlayerAttached}, playerDead={snapshot.PlayerDead}, valkyrieActive={snapshot.ValkyrieActive}, guardianPower={player.GetGuardianPowerName()}, deathlinkChoice={deathlinkChoice}";
            return true;
        }

        internal static void SetDebugTimeOfDay(float dayFraction, Action<string> addOutput)
        {
            if (EnvMan.instance == null)
            {
                addOutput("ERROR: EnvMan is not ready");
                return;
            }

            if (dayFraction < 0f)
            {
                EnvMan.instance.m_debugTimeOfDay = false;
                addOutput("OK: local debug time of day reset");
                return;
            }

            EnvMan.instance.m_debugTimeOfDay = true;
            EnvMan.instance.m_debugTime = Mathf.Clamp01(dayFraction);
            addOutput($"OK: local debug time of day set to {EnvMan.instance.m_debugTime:F3}");
        }

        internal static void SetDebugEnvironment(string environmentName, Action<string> addOutput)
        {
            if (EnvMan.instance == null)
            {
                addOutput("ERROR: EnvMan is not ready");
                return;
            }

            if (environmentName.Equals("reset", StringComparison.OrdinalIgnoreCase) ||
                environmentName.Equals("none", StringComparison.OrdinalIgnoreCase) ||
                environmentName.Equals("clearenv", StringComparison.OrdinalIgnoreCase))
            {
                EnvMan.instance.m_debugEnv = "";
                addOutput("OK: local debug environment reset");
                return;
            }

            EnvSetup environment = EnvMan.instance.GetEnv(environmentName);
            if (environment == null)
            {
                addOutput($"ERROR: Environment not found: {environmentName}");
                return;
            }

            EnvMan.instance.m_debugEnv = environment.m_name;
            addOutput($"OK: local debug environment set to {environment.m_name}");
        }

        private struct PlayerStateSnapshot
        {
            public bool PlayerInIntro;
            public bool PlayerAttached;
            public bool PlayerDead;
            public bool ValkyrieActive;
            public float HeightAboveGround;
        }

        private static void SetServerPassword(string password)
        {
            PropertyInfo? property = typeof(FejdStartup).GetProperty("ServerPassword", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            MethodInfo? setter = property?.GetSetMethod(true);
            if (setter == null)
            {
                valheimCLIPlugin.Log.LogWarning("Could not set FejdStartup.ServerPassword; server password was not applied.");
                return;
            }

            setter.Invoke(null, new object[] { password });
        }

        private sealed class FrozenCharacterAnchor : MonoBehaviour
        {
            private Vector3 _position;
            private Quaternion _rotation;
            private Character? _character;
            private BaseAI? _baseAI;
            private Rigidbody? _body;
            private RigidbodyConstraints _originalConstraints;
            private bool _initialized;

            public void Initialize(Vector3 position, Quaternion rotation)
            {
                _position = position;
                _rotation = rotation;
                _character = GetComponent<Character>();
                _baseAI = GetComponent<BaseAI>();
                _body = GetComponent<Rigidbody>();
                if (_body != null)
                {
                    _originalConstraints = _body.constraints;
                    _body.linearVelocity = Vector3.zero;
                    _body.angularVelocity = Vector3.zero;
                    _body.constraints = RigidbodyConstraints.FreezeAll;
                }

                _initialized = true;
                ApplyFrozenState();
            }

            private void LateUpdate()
            {
                if (!_initialized)
                {
                    return;
                }

                if (_character == null || _character.IsDead())
                {
                    RestoreBody();
                    Destroy(this);
                    return;
                }

                ApplyFrozenState();
            }

            private void ApplyFrozenState()
            {
                if (_baseAI != null)
                {
                    _baseAI.SetHuntPlayer(false);
                    _baseAI.StopMoving();
                    _baseAI.enabled = false;
                }

                if (_character != null)
                {
                    _character.SetMoveDir(Vector3.zero);
                }

                if (_body != null)
                {
                    _body.linearVelocity = Vector3.zero;
                    _body.angularVelocity = Vector3.zero;
                }

                transform.SetPositionAndRotation(_position, _rotation);
            }

            private void RestoreBody()
            {
                if (_body == null)
                {
                    return;
                }

                _body.constraints = _originalConstraints;
            }
        }
    }
}

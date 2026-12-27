using System;
using System.Diagnostics;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OWML.ModHelper;

namespace Xunji.OuterWildsBridge;

// All game calls happen in Unity's Update. Only an immutable JSON snapshot crosses the thread boundary.
public sealed class OuterWildsBridge : ModBehaviour
{
    private StateServer? server;
    private int pid;
    private string process = "";
    private float nextSample;

    private void OnEnable()
    {
        if (server != null) return;
        try
        {
            using var current = Process.GetCurrentProcess();
            pid = current.Id;
            process = current.ProcessName;
            nextSample = 0;
            server = new StateServer();
        }
        catch (Exception)
        {
            // A busy port or unsupported runtime must not interfere with gameplay.
            StopServer();
        }
    }

    private void Update()
    {
        if (server == null) return;
        float now = UnityEngine.Time.realtimeSinceStartup;
        if (now < nextSample) return;
        nextSample = now + 0.5f;
        try
        {
            var scene = LoadManager.GetCurrentScene();
            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var state = new JObject
            {
                ["version"] = 1,
                ["pid"] = pid,
                ["process"] = process,
                ["timestampMs"] = timestamp,
                ["scene"] = scene.ToString(),
                ["paused"] = OWTime.IsPaused()
            };
            if (!LoadManager.IsBusy() && (scene == OWScene.SolarSystem || scene == OWScene.EyeOfTheUniverse))
                ReadPlayer(state, scene);
            else
                state["mode"] = "menu";
            server.Publish(state.ToString(Formatting.None), timestamp);
        }
        catch (Exception)
        {
            // Game objects may disappear during a scene transition. Never replay the previous scene.
            server.Clear();
        }
    }

    private static void ReadPlayer(JObject state, OWScene scene)
    {
        var player = Locator.GetPlayerTransform();
        if (player == null || PlayerState.IsDead()) return;
        if (OWTime.IsPaused() || PlayerState.InMapView() || PlayerState.UsingShipComputer() ||
            PlayerState.InConversation() || OWInput.IsInputMode(InputMode.Menu))
        {
            state["mode"] = "menu";
            return;
        }

        bool flying = PlayerState.AtFlightConsole() || PlayerState.InLandingView();
        state["mode"] = flying ? "ship" : "foot";
        var resources = player.GetComponent<PlayerResources>();
        if (resources != null)
            Percent(state, "health", resources.GetHealthFraction());
        if (flying)
        {
            var ship = Locator.GetShipTransform();
            var tanks = ship != null ? ship.GetComponentInChildren<ShipResources>() : null;
            if (tanks != null)
            {
                Percent(state, "fuel", tanks.GetFractionalFuel());
                Percent(state, "oxygen", tanks.GetFractionalOxygen());
            }
        }
        else if (resources != null && PlayerState.IsWearingSuit())
        {
            Percent(state, "fuel", resources.GetFuelFraction());
            Percent(state, "oxygen", resources.GetOxygenFraction());
        }

        var detector = Locator.GetPlayerSectorDetector();
        var sector = detector != null && detector.IsWithinASector() ? detector.GetLastEnteredSector() : null;
        // Interior sectors are often unnamed. Only use an actual named parent, never a guessed planet.
        for (int i = 0; i < 8 && sector != null; i++, sector = sector.GetParentSector())
        {
            var name = sector.GetName();
            if (name == Sector.Name.Unnamed) continue;
            state["location"] = name.ToString();
            break;
        }
        if (scene == OWScene.SolarSystem && TimeLoop.IsTimeLoopEnabled())
        {
            float elapsed = TimeLoop.GetSecondsElapsed();
            if (elapsed >= 0 && elapsed < int.MaxValue) state["loopSeconds"] = (int)elapsed;
        }
    }

    private static void Percent(JObject state, string name, float fraction)
    {
        if (!float.IsInfinity(fraction) && !float.IsNaN(fraction))
            state[name] = (int)Math.Round(100 * Math.Max(0f, Math.Min(1f, fraction)));
    }

    private void OnDisable() => StopServer();
    private void OnDestroy() => StopServer();
    private void OnApplicationQuit() => StopServer();

    private void StopServer()
    {
        server?.Dispose();
        server = null;
    }
}

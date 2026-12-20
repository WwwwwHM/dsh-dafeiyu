using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using StsLogger = MegaCrit.Sts2.Core.Logging.Logger;
using LogType = MegaCrit.Sts2.Core.Logging.LogType;

namespace Dafeiyu.Core;

[ModInitializer(nameof(Initialize))]
public partial class MainFile : Node
{
    public const string ModId = "Dafeiyu";

    public static StsLogger Logger { get; } = new(ModId, LogType.Generic);

    public static void Initialize()
    {
        try
        {
            Logger.Info("Dafeiyu mod initializing...");
            var harmony = new Harmony(ModId);
            harmony.PatchAll(Assembly.GetExecutingAssembly());
            AttachController();
            Logger.Info("Dafeiyu mod initialized.");
        }
        catch (Exception ex)
        {
            Logger.Error("Dafeiyu init failed: " + ex);
        }
    }

    public static void AttachController()
    {
        try
        {
            var game = NGame.Instance;
            if (game == null)
            {
                Logger.Warn("NGame.Instance not ready yet; waiting for _Ready patch.");
                return;
            }
            if (game.GetNodeOrNull<FishController>("DafeiyuController") != null)
            {
                return;
            }
            var controller = new FishController { Name = "DafeiyuController" };
            game.AddChild(controller);
            Logger.Info("Dafeiyu controller attached to NGame.");
        }
        catch (Exception ex)
        {
            Logger.Error("Dafeiyu attach failed: " + ex);
        }
    }
}

[HarmonyPatch(typeof(NGame), nameof(NGame._Ready))]
public static class GameReadyPatch
{
    public static void Postfix(NGame __instance)
    {
        MainFile.AttachController();
    }
}

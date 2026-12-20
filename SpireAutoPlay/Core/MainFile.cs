using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using StsLogger = MegaCrit.Sts2.Core.Logging.Logger;
using LogType = MegaCrit.Sts2.Core.Logging.LogType;

namespace SpireAutoPlay.Core;

[ModInitializer(nameof(Initialize))]
public partial class MainFile : Node
{
    public const string ModId = "SpireAutoPlay";

    public static StsLogger Logger { get; } = new(ModId, LogType.Generic);

    public static void Initialize()
    {
        try
        {
            Logger.Info("SpireAutoPlay mod initializing...");
            var harmony = new Harmony(ModId);
            harmony.PatchAll(Assembly.GetExecutingAssembly());
            AttachController();
            Logger.Info("SpireAutoPlay mod initialized.");
        }
        catch (Exception ex)
        {
            Logger.Error("SpireAutoPlay init failed: " + ex);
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
            if (game.GetNodeOrNull<AutoPlayController>("SpireAutoPlayController") != null)
            {
                return;
            }
            var controller = new AutoPlayController { Name = "SpireAutoPlayController" };
            game.AddChild(controller);
            Logger.Info("SpireAutoPlay controller attached to NGame.");
        }
        catch (Exception ex)
        {
            Logger.Error("SpireAutoPlay attach failed: " + ex);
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

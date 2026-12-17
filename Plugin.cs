using System.IO;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using EntityStates.Railgunner.Scope;
using HarmonyLib;
using RiskOfOptions;
using RiskOfOptions.OptionConfigs;
using RiskOfOptions.Options;
using RoR2;
using UnityEngine;

namespace RailgunnerToggleAim;

[BepInPlugin(Id, "Railgunner Toggle Aim", "1.0.0")]
[BepInDependency(RiskOfOptions.PluginInfo.PLUGIN_GUID)]
[HarmonyPatch(typeof(PlayerCharacterMasterController), "PollButtonInput")]
public sealed class Plugin : BaseUnityPlugin
{
    private const string Id = "hariyomari.railgunnertoggleaim";
    private static readonly ConditionalWeakTable<InputBankTest, ScopeInput> Inputs = new();
    private static ConfigEntry<bool> enabledSetting { get; set; }
    private static ConfigEntry<bool> allowSprint { get; set; }
    private Harmony harmony;

    private void Awake()
    {
        enabledSetting = Config.Bind("Controls", "Enabled", true,
            "Tap Secondary to toggle aim. Turn this off to hold Secondary instead (original behaviour).");
        allowSprint = Config.Bind("Controls", "Allow sprinting while aiming", true,
            "Sprinting cancels your aim by default, so when this is off, you can't sprint while scoped.");

        ModSettingsManager.SetModDescription("Tap Secondary to scope in or out.");
        ModSettingsManager.AddOption(new CheckBoxOption(enabledSetting));
        ModSettingsManager.AddOption(new CheckBoxOption(allowSprint, new CheckBoxConfig
        {
            checkIfDisabled = () => !enabledSetting.Value
        }));

        harmony = Harmony.CreateAndPatchAll(typeof(Plugin), Id);
    }

    private void Start()
    {
        using var icon = typeof(Plugin).Assembly.GetManifestResourceStream("RailgunnerToggleAim.icon.png");
        using var reader = new BinaryReader(icon);
        var texture = new Texture2D(2, 2);
        if (texture.LoadImage(reader.ReadBytes((int)icon.Length)))
        {
            var bounds = new Rect(0, 0, texture.width, texture.height);
            ModSettingsManager.SetModIcon(Sprite.Create(texture, bounds, new Vector2(0.5f, 0.5f)));
        }
    }

    private void OnDestroy() => harmony?.UnpatchSelf();

    // PollButtonInput already handles the local player's bindings
    [HarmonyPostfix]
    private static void AfterPoll(PlayerCharacterMasterController __instance,
        CharacterBody ___body, InputBankTest ___bodyInputs)
    {
        if (___body.baseNameToken != "RAILGUNNER_BODY_NAME")
            return;

        if (!enabledSetting.Value || __instance.networkUser?.localUser?.isUIFocused != false)
        {
            Inputs.Remove(___bodyInputs);
            return;
        }

        var secondary = ___body.skillLocator?.secondary;
        if (!secondary || !secondary.skillDef || !secondary.stateMachine)
            return;

        var activation = secondary.activationState.stateType;
        if (activation != typeof(WindUpScopeHeavy) && activation != typeof(WindUpScopeLight))
            return;

        var machine = secondary.stateMachine;

        // a quick tap can end while the scope is still queued
        bool scoping = machine.state is BaseWindUp or BaseActive
            || (machine.HasPendingState() && machine.IsInMainState());

        Inputs.GetOrCreateValue(___bodyInputs).Apply(ref ___bodyInputs.skill2, ref ___bodyInputs.sprint,
            scoping, machine.state is BaseWindDown, allowSprint.Value);
    }
}

internal sealed class ScopeInput
{
    private bool wasHeld;

    public void Apply(ref InputBankTest.ButtonState secondary, ref InputBankTest.ButtonState sprint,
        bool scoping, bool windingDown, bool allowSprint)
    {
        // wasDown includes our changes, so track the button separately
        bool pressed = secondary.down && !wasHeld;
        wasHeld = secondary.down;

        // don't reopen the scope after an interruption
        secondary.down = scoping ? secondary.wasDown && !pressed : pressed && !windingDown;
        secondary.hasPressBeenClaimed = scoping && secondary.down;

        // BaseActive already closes the scope when a sprint starts
        if (scoping && !allowSprint)
            sprint.down = false;
    }
}

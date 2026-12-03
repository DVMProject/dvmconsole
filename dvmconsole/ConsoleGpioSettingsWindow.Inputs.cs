// SPDX-License-Identifier: AGPL-3.0-only
/**
* Digital Voice Modem - Desktop Dispatch Console
* AGPLv3 Open Source. Use is subject to license terms.
* DO NOT ALTER OR REMOVE COPYRIGHT NOTICES OR THIS FILE HEADER.
*
* @package DVM / Desktop Dispatch Console
* @license AGPLv3 License (https://opensource.org/licenses/AGPL-3.0)
*
*   Copyright (C) 2026 C. Lovell, Dev_Ranger
*/

using System.ComponentModel;
using System.Windows;

namespace dvmconsole
{
    public partial class ConsoleGpioSettingsWindow
    {
        public sealed record InputActionChoice(ConsoleGpioInputAction Action, string Label, string Description);
        public sealed record InputTargetChoice(string Label, string SystemName, bool AllSystems);

        public sealed class InputRow : INotifyPropertyChanged
        {
            private ConsoleGpioInputAction action;
            public string Label { get; }
            public string Name { get; set; }
            public string DestinationRid { get; set; }
            public List<InputTargetChoice> Targets { get; } = new();
            public InputTargetChoice Target { get; set; }
            public InputActionChoice[] ActionChoices { get; } = CreateInputActionChoices();
            public ConsoleGpioInputAction Action
            {
                get => action;
                set
                {
                    action = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
                }
            }
            public Visibility TargetVisibility => Action is ConsoleGpioInputAction.SendPage or ConsoleGpioInputAction.ReconnectFne
                ? Visibility.Visible : Visibility.Collapsed;
            public Visibility PageVisibility => Action == ConsoleGpioInputAction.SendPage ? Visibility.Visible : Visibility.Collapsed;
            public string Description => ActionChoices.FirstOrDefault(choice => choice.Action == Action)?.Description;
            public event PropertyChangedEventHandler PropertyChanged;

            internal InputRow(int index, ConsoleGpioInputSettings settings, IEnumerable<Codeplug.System> systems)
            {
                Label = $"A{index}";
                Name = settings.Name;
                DestinationRid = settings.DestinationRid;
                Action = settings.Action;
                Targets.Add(new("All Systems", string.Empty, true));
                Targets.AddRange(systems.Select(system => new InputTargetChoice(system.Name, system.Name, false)));
                Target = settings.AllSystems ? Targets[0] : Targets.FirstOrDefault(target => !target.AllSystems &&
                    ResourceIdentity.SystemMatches(target.SystemName, settings.SystemName));
                if (Target == null && !string.IsNullOrEmpty(settings.SystemName))
                {
                    Target = new(settings.SystemName + " (unavailable)", settings.SystemName, false);
                    Targets.Add(Target);
                }
            }

            internal ConsoleGpioInputSettings ToSettings() => new()
            {
                Name = Name, Action = Action, DestinationRid = DestinationRid,
                SystemName = Target?.SystemName ?? string.Empty, AllSystems = Target?.AllSystems == true
            };
        }

        private static InputActionChoice[] CreateInputActionChoices()
        {
            var choices = new List<InputActionChoice> { new(ConsoleGpioInputAction.Disabled, "Disabled", "No action.") };
            for (int slot = 1; slot <= PttBindingPalette.SlotCount; slot++)
                choices.Add(new((ConsoleGpioInputAction)slot, $"PTT {slot} - {PttBindingPalette.Names[slot - 1]}",
                    slot == 1 ? "Momentary only. Requires a green Ctrl + left-click resource selection; no selection means no TX. Never keys all resources." :
                    "Momentary only: press to transmit, release to stop. Uses the existing binding target and TX timeout; never latches."));
            choices.AddRange(new InputActionChoice[]
            {
                new(ConsoleGpioInputAction.AcknowledgePages, "Acknowledge pages", "Silence and acknowledge all pending received page alerts."),
                new(ConsoleGpioInputAction.ReconnectFne, "Reconnect FNE", "Reconnect the selected system or all systems once per press. WARNING: interrupts active calls."),
                new(ConsoleGpioInputAction.SendPage, "Send P25 page", "Send one page per press to the explicit system target and destination RID."),
                new(ConsoleGpioInputAction.ToggleRxMute, "Toggle local RX mute", "Toggle live local RX and web-stream audio. Does not mute recordings, patch forwarding, or local alerts."),
                new(ConsoleGpioInputAction.MomentaryRxMute, "Momentary local RX mute", "Mute live local RX and web-stream audio while pressed. Release to restore audio."),
                new(ConsoleGpioInputAction.CancelTones, "Cancel outgoing tones", "Cancel active generated alert tones, QCII and DTMF. Does not cancel microphone PTT or future schedules.")
            });
            return choices.ToArray();
        }
    }
}

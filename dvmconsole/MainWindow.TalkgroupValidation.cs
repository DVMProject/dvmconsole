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
using System.Windows;
using System.Linq;
using dvmconsole.Controls;
using fnecore;

namespace dvmconsole
{
    public partial class MainWindow
    {
        private const string TG_UNAVAILABLE_MESSAGE = "Target TG unavailable on FNE";
        private const string TG_ENCRYPTION_REQUIRED_MESSAGE = "Target TG requires encryption. Clear transmit is blocked.";
        private const string TG_CLEAR_REQUIRED_MESSAGE = "Target TG is clear-only. Encrypted transmit is blocked.";
        private const string FNE_DISCONNECTED_MESSAGE = "FNE system disconnected. Transmit disabled.";
        private const string PATCH_EDIT_PTT_BLOCKED_MESSAGE = "PTT is disabled while patch editing is active.";

        private bool IsPatchEditModeActive()
        {
            return patchGroupsWindow?.IsAnyGroupEditing == true;
        }

        private bool CanStartPttOutsidePatchEditMode(bool showWarning = true)
        {
            if (!IsPatchEditModeActive())
                return true;

            Log.WriteWarning("PTT start blocked because patch edit mode is active.");
            if (showWarning)
                ShowConsoleTransmitError(PATCH_EDIT_PTT_BLOCKED_MESSAGE, "Patch Editing Active");

            return false;
        }

        private bool CanStartChannelPtt(ChannelBox channel)
        {
            int popupVersion = transmitErrorVersion;
            bool canStart = CanStartChannelPtt(channel, showWarning: true);
            if (!canStart && popupVersion == transmitErrorVersion)
                SignalConsoleGpioPttDenied();
            return canStart;
        }

        private bool CanStartChannelPtt(ChannelBox channel, bool showWarning)
        {
            if (App.NoAudio)
            {
                if (showWarning)
                    ShowConsoleTransmitError(App.NO_AUDIO_MESSAGE, "No Local Audio");
                return false;
            }
            if (channel == null || channel.IsLocalPlayback)
                return true;

            if (channel.PttTimedOut)
            {
                PlayTransmitTimeoutAlert(true);
                return false;
            }

            // Do not replace a generated tone or group-forwarding stream with keyboard/mouse PTT.
            if (channel.TxStreamId != 0 && !channel.PttState)
                return false;

            if (!CanStartPttOutsidePatchEditMode(showWarning))
                return false;

            if (!TryResolveChannelEndpoint(channel, out Codeplug.Channel cpgChannel, out Codeplug.System system, out PeerSystem fne, out _))
                return false;

            if (cpgChannel.RxOnly || channel.IsRxOnly)
                return false;
            if (!ValidateFneConnectionAvailable(system.Name, channel, null, showWarning))
                return false;
            if (!ValidateP25Transmit(cpgChannel, channel, showWarning))
                return false;
            if (!ValidateNxdnTransmit(cpgChannel, channel, showWarning))
                return false;
            if (!ValidateDmrTransmit(cpgChannel, channel, showWarning))
                return false;
            if (!ValidateAnalogTransmit(cpgChannel, showWarning))
                return false;
            return ValidateTalkgroupAvailability(fne, cpgChannel, channel, showWarning);
        }

        private bool ValidateTalkgroupAvailability(PeerSystem fne, Codeplug.Channel cpgChannel, ChannelBox channel, bool showWarning = true)
        {
            if (fne == null || cpgChannel == null || channel == null)
                return false;

            if (!ValidateNxdnTransmit(cpgChannel, channel, showWarning))
                return false;
            if (!ValidateDmrTransmit(cpgChannel, channel, showWarning))
                return false;
            if (!ValidateAnalogTransmit(cpgChannel, showWarning))
                return false;

            string systemName = cpgChannel.System ?? fne.ConfiguredSystemName ?? fne.SystemName;
            if (!IsFneSystemConnected(systemName))
            {
                Log.WriteWarning($"TX blocked on FNE '{systemName}' because the peer is disconnected.");
                return false;
            }

            if (fne.IsTalkgroupAvailable(cpgChannel))
            {
                TalkgroupStrapping strapping = fne.GetTalkgroupStrapping(cpgChannel);
                // Use the same effective TX state as the encoders. Analog inversion is not encryption.
                bool encrypted = channel.IsTxEncrypted && cpgChannel.HasEncryptionConfig();
                string error = strapping == TalkgroupStrapping.EncryptedOnly && !encrypted
                    ? TG_ENCRYPTION_REQUIRED_MESSAGE
                    : strapping == TalkgroupStrapping.ClearOnly && encrypted ? TG_CLEAR_REQUIRED_MESSAGE : null;
                if (error == null)
                    return true;

                Log.WriteWarning($"({systemName}) TX blocked on {cpgChannel.Name} (TG {cpgChannel.Tgid}): {error}");
                if (showWarning)
                    ShowConsoleTransmitError($"{systemName} / {cpgChannel.Name} (TG {cpgChannel.Tgid})\n{error}", "Talkgroup Encryption Mismatch");
                return false;
            }

            Log.WriteWarning(
                $"TG validation blocked on FNE '{fne.SystemName}' for channel '{cpgChannel.Name}' " +
                $"(mode={cpgChannel.Mode}, tgid={cpgChannel.Tgid}, slot={cpgChannel.Slot}): " +
                fne.DescribeTalkgroupAvailability(cpgChannel));

            if (showWarning)
                ShowConsoleTransmitError(TG_UNAVAILABLE_MESSAGE, "Unavailable Talkgroup");
            return false;
        }

        private bool ValidateTalkgroupAvailability(PeerSystem fne, Codeplug.Channel cpgChannel, ChannelBox channel, Action<ChannelBox> rollback)
        {
            string systemName = cpgChannel?.System ?? fne?.ConfiguredSystemName ?? fne?.SystemName;
            if (!ValidateFneConnectionAvailable(systemName, channel, rollback))
                return false;

            if (ValidateTalkgroupAvailability(fne, cpgChannel, channel))
                return true;

            if (channel != null && rollback != null)
                Dispatcher.Invoke(() => rollback(channel));

            return false;
        }

        private bool ValidateFneConnectionAvailable(string systemName, ChannelBox channel = null, Action<ChannelBox> rollback = null, bool showWarning = true)
        {
            if (isShuttingDown || isReloadingResources)
            {
                if (channel != null && rollback != null)
                    Dispatcher.Invoke(() => rollback(channel));
                return false;
            }
            string normalizedSystemName = NormalizeChannelSystemName(systemName);
            if (IsFneSystemConnected(normalizedSystemName))
                return true;

            if (channel != null)
                channel.SetFneConnectionWarning(true, $"{normalizedSystemName} FNE disconnected. Transmit disabled.");

            if (channel != null && rollback != null)
                Dispatcher.Invoke(() => rollback(channel));

            Log.WriteWarning($"TX blocked because FNE system '{normalizedSystemName}' is disconnected.");
            if (showWarning)
                ShowConsoleTransmitError(FNE_DISCONNECTED_MESSAGE, "FNE Disconnected");

            return false;
        }
    }
}

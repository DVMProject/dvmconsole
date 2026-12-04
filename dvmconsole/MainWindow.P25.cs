// SPDX-License-Identifier: AGPL-3.0-only
/**
* Digital Voice Modem - Desktop Dispatch Console
* AGPLv3 Open Source. Use is subject to license terms.
* DO NOT ALTER OR REMOVE COPYRIGHT NOTICES OR THIS FILE HEADER.
*
* @package DVM / Desktop Dispatch Console
* @license AGPLv3 License (https://opensource.org/licenses/AGPL-3.0)
*
*   Copyright (C) 2024-2025 Caleb, K4PHP
*   Copyright (C) 2025 Bryan Biedenkapp, N2PLL
*   Copyright (C) 2025 Lorenzo L Romero, K2LLR
*   Copyright (C) 2026 C. Lovell, Dev_Ranger
*
*/

using System.Security.Cryptography;
using System.Windows;

using NWaves.Signals;

using dvmconsole.Controls;

using Constants = fnecore.Constants;
using fnecore;
using fnecore.P25;

namespace dvmconsole
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml.
    /// </summary>
    public partial class MainWindow : Window
    {

        /*
        ** Methods
        */

        /// <summary>
        /// Applies the individual resource's key requirement to every P25 transmit entry point.
        /// </summary>
        private bool ValidateP25Transmit(Codeplug.Channel config, ChannelBox channel, bool showWarning = false)
        {
            if (config.GetChannelMode() != Codeplug.ChannelMode.P25)
                return true;

            if (config.ValidateP25EncryptionConfig(out string error))
            {
                if (!channel.IsTxEncrypted || channel.HasLoadedTransmitKey())
                    return true;
                error = "P25 encryption key is unavailable. Load the key before transmitting.";
            }

            Log.WriteWarning($"({config.System}) P25 TX blocked on {config.Name}: {error}");
            if (showWarning)
                Dispatcher.Invoke(() => MessageBox.Show($"{config.Name}: {error}", "P25 Transmit Unavailable",
                    MessageBoxButton.OK, MessageBoxImage.Warning));
            return false;
        }

        /// <summary>
        /// A failed crypto operation must never reach the LDU buffers or network sender.
        /// </summary>
        private static bool TryEncryptP25Frame(ChannelBox channel, Codeplug.Channel config, byte[] imbe)
        {
            try
            {
                if (channel.P25CryptoStreamId != channel.TxStreamId)
                {
                    RandomNumberGenerator.Fill(channel.P25TxMi);
                    channel.P25CryptoStreamId = channel.TxStreamId;
                }

                if (channel.p25N == 0)
                {
                    if (!channel.Crypter.Prepare(config.GetAlgoId(), config.GetKeyId(), channel.P25TxMi))
                        return false;
                }

                if (!channel.Crypter.Process(imbe, channel.p25N < 9U ? P25DUID.LDU1 : P25DUID.LDU2))
                    return false;

                if (channel.p25N == 17U)
                {
                    P25Crypto.CycleP25Lfsr(channel.P25TxMi);
                    if (!channel.Crypter.Prepare(config.GetAlgoId(), config.GetKeyId(), channel.P25TxMi))
                        return false;
                }
                return true;
            }
            catch (Exception ex) when (ex is CryptographicException || ex is ArgumentException || ex is InvalidOperationException)
            {
                // Do not log crypto exception details or any key material.
                return false;
            }
        }

        /// <summary>
        /// Fence queued frames immediately, then release only the failed stream on the UI thread.
        /// </summary>
        private void FailP25Transmission(ChannelBox channel, Codeplug.Channel config, Codeplug.System system,
            PeerSystem fne, uint stream, uint? sourceIdOverride)
        {
            channel.P25FailedStreamId = stream;
            Array.Clear(channel.netLDU1);
            Array.Clear(channel.netLDU2);
            Log.WriteError($"({system.Name}) P25 TX stopped on {config.Name}: encryption failed; refusing clear fallback.");
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (channel.TxStreamId != stream)
                    return;

                channel.HoldState = false;
                // The tone worker owns its terminator/session cleanup after cancellation.
                if (StopTonePlaybackForChannel(channel, sendFallbackEndSignal: false))
                    return;

                try
                {
                    EndTarTxRecording(channel, system, config);
                    StopGroupTransmissionsForChannel(channel);
                    if (channel.TxStreamId == stream && IsFneSystemConnected(system.Name))
                        fne.SendP25TDU(sourceIdOverride ?? uint.Parse(config.GetSourceRid(system)), uint.Parse(config.Tgid), false, stream);
                }
                catch (Exception)
                {
                    Log.WriteWarning($"({system.Name}) P25 crypto failure call-end could not be sent on {config.Name}.");
                }
                finally
                {
                    channel.PttState = false;
                    channel.ReleaseAllPttInputs();
                    channel.PatchForwardingTxState = false;
                    channel.PageState = false;
                    ResetChannel(channel);
                    channel.VolumeMeterLevel = 0;
                }
            }));
        }

        /// <summary>
        /// Helper to encode and transmit PCM audio as P25 IMBE frames.
        /// </summary>
        /// <param name="pcm"></param>
        /// <param name="fne"></param>
        /// <param name="channel"></param>
        /// <param name="cpgChannel"></param>
        /// <param name="system"></param>
        /// <param name="capturedImbe">A captured IMBE codeword (raw P25 tone capture) to transmit for this
        /// frame instead of encoding <paramref name="pcm"/>; <paramref name="pcm"/> then only drives the volume meter.</param>
        private void P25EncodeAudioFrame(byte[] pcm, PeerSystem fne, ChannelBox channel, Codeplug.Channel cpgChannel, Codeplug.System system, uint? sourceIdOverride = null, ushort? generatedToneFrequencyHz = null, bool suppressToneDetection = false, byte[] capturedImbe = null)
        {
            uint stream = channel.TxStreamId;
            lock (channel.P25Sync)
            {
                if (stream == 0 || channel.TxStreamId != stream || channel.P25EndedStreamId == stream)
                    return;
                P25EncodeAudioFrameCore(pcm, fne, channel, cpgChannel, system, sourceIdOverride, generatedToneFrequencyHz, suppressToneDetection, capturedImbe);
            }
        }

        /// <summary>Encodes one frame while the caller owns the channel's P25 transmit lock.</summary>
        private void P25EncodeAudioFrameCore(byte[] pcm, PeerSystem fne, ChannelBox channel, Codeplug.Channel cpgChannel, Codeplug.System system, uint? sourceIdOverride = null, ushort? generatedToneFrequencyHz = null, bool suppressToneDetection = false, byte[] capturedImbe = null)
        {
            uint stream = channel.TxStreamId;
            if (stream == 0 || channel.P25FailedStreamId == stream)
                return;

            if (!cpgChannel.ValidateP25EncryptionConfig(out _))
            {
                FailP25Transmission(channel, cpgChannel, system, fne, stream, sourceIdOverride);
                return;
            }

            bool encryptCall = channel.IsTxEncrypted && cpgChannel.HasEncryptionConfig();

            if (channel.p25N > 17)
                channel.p25N = 0;
            if (channel.p25N == 0)
                FneUtils.Memset(channel.netLDU1, 0, 9 * 25);
            if (channel.p25N == 9)
                FneUtils.Memset(channel.netLDU2, 0, 9 * 25);

            // Log.Logger.Debug($"BYTE BUFFER {FneUtils.HexDump(pcm)}");

            //// pre-process: apply gain to PCM audio frames
            //if (Program.Configuration.TxAudioGain != 1.0f)
            //{
            //    BufferedWaveProvider buffer = new BufferedWaveProvider(waveFormat);
            //    buffer.AddSamples(pcm, 0, pcm.Length);

            //    VolumeWaveProvider16 gainControl = new VolumeWaveProvider16(buffer);
            //    gainControl.Volume = Program.Configuration.TxAudioGain;
            //    gainControl.Read(pcm, 0, pcm.Length);
            //}

            int smpIdx = 0;
            short[] samples = new short[FneSystemBase.MBE_SAMPLES_LENGTH];
            for (int pcmIdx = 0; pcmIdx < pcm.Length; pcmIdx += 2)
            {
                samples[smpIdx] = (short)((pcm[pcmIdx + 1] << 8) + pcm[pcmIdx + 0]);
                smpIdx++;
            }

            Dispatcher.BeginInvoke(new Action(() =>
                UpdateVolumeMeterFromSamples(channel, samples, VolumeMeterSource.ConsoleTx)));

            // Convert to floats
            float[] fSamples = AudioConverter.PcmToFloat(samples);

            // Convert to signal
            DiscreteSignal signal = new DiscreteSignal(8000, fSamples, true);

            // encode PCM samples into IMBE codewords
            byte[] imbe = new byte[FneSystemBase.IMBE_BUF_LEN];

            if (capturedImbe != null && capturedImbe.Length == FneSystemBase.IMBE_BUF_LEN)
            {
                // a captured codeword goes out as captured; copy it so encryption never alters the loaded tone
                channel.ToneDetector.Reset();
                Buffer.BlockCopy(capturedImbe, 0, imbe, 0, FneSystemBase.IMBE_BUF_LEN);
            }
            else if (generatedToneFrequencyHz.HasValue)
            {
                channel.ToneDetector.Reset();
                MBEToneGenerator.IMBEEncodeSingleTone(generatedToneFrequencyHz.Value, imbe);
            }
            else
            {
                int tone = 0;

                if (!suppressToneDetection) // TODO: Disable/enable detection
                {
                    tone = channel.ToneDetector.Detect(signal);
                }
                else
                    channel.ToneDetector.Reset();

                if (tone > 0)
                {
                    MBEToneGenerator.IMBEEncodeSingleTone((ushort)tone, imbe);
                    Log.WriteLine($"({system.Name}) P25D: {tone} HZ TONE DETECT");
                }
                else
                {
                    // do we have the external vocoder library?
                    if (channel.ExternalVocoderEnabled)
                    {
                        if (channel.ExtFullRateVocoder == null)
                            channel.ExtFullRateVocoder = new AmbeVocoder(true);

                        channel.ExtFullRateVocoder.EncoderAgcEnabled = IsAudioInputAgcEnabled();
                        channel.ExtFullRateVocoder.encode(samples, out imbe);
                    }
                    else
                    {
                        if (channel.Encoder == null)
                            channel.Encoder = new MBEEncoder(MBE_MODE.IMBE_88BIT);

                        channel.Encoder.encode(samples, imbe);
                    }
                }
            }
            // Log.Logger.Debug($"IMBE {FneUtils.HexDump(imbe)}");

            if (encryptCall && !TryEncryptP25Frame(channel, cpgChannel, imbe))
            {
                FailP25Transmission(channel, cpgChannel, system, fne, stream, sourceIdOverride);
                return;
            }

            // fill the LDU buffers appropriately
            switch (channel.p25N)
            {
                // LDU1
                case 0:
                    Buffer.BlockCopy(imbe, 0, channel.netLDU1, 10, FneSystemBase.IMBE_BUF_LEN);
                    break;
                case 1:
                    Buffer.BlockCopy(imbe, 0, channel.netLDU1, 26, FneSystemBase.IMBE_BUF_LEN);
                    break;
                case 2:
                    Buffer.BlockCopy(imbe, 0, channel.netLDU1, 55, FneSystemBase.IMBE_BUF_LEN);
                    break;
                case 3:
                    Buffer.BlockCopy(imbe, 0, channel.netLDU1, 80, FneSystemBase.IMBE_BUF_LEN);
                    break;
                case 4:
                    Buffer.BlockCopy(imbe, 0, channel.netLDU1, 105, FneSystemBase.IMBE_BUF_LEN);
                    break;
                case 5:
                    Buffer.BlockCopy(imbe, 0, channel.netLDU1, 130, FneSystemBase.IMBE_BUF_LEN);
                    break;
                case 6:
                    Buffer.BlockCopy(imbe, 0, channel.netLDU1, 155, FneSystemBase.IMBE_BUF_LEN);
                    break;
                case 7:
                    Buffer.BlockCopy(imbe, 0, channel.netLDU1, 180, FneSystemBase.IMBE_BUF_LEN);
                    break;
                case 8:
                    Buffer.BlockCopy(imbe, 0, channel.netLDU1, 204, FneSystemBase.IMBE_BUF_LEN);
                    break;

                // LDU2
                case 9:
                    Buffer.BlockCopy(imbe, 0, channel.netLDU2, 10, FneSystemBase.IMBE_BUF_LEN);
                    break;
                case 10:
                    Buffer.BlockCopy(imbe, 0, channel.netLDU2, 26, FneSystemBase.IMBE_BUF_LEN);
                    break;
                case 11:
                    Buffer.BlockCopy(imbe, 0, channel.netLDU2, 55, FneSystemBase.IMBE_BUF_LEN);
                    break;
                case 12:
                    Buffer.BlockCopy(imbe, 0, channel.netLDU2, 80, FneSystemBase.IMBE_BUF_LEN);
                    break;
                case 13:
                    Buffer.BlockCopy(imbe, 0, channel.netLDU2, 105, FneSystemBase.IMBE_BUF_LEN);
                    break;
                case 14:
                    Buffer.BlockCopy(imbe, 0, channel.netLDU2, 130, FneSystemBase.IMBE_BUF_LEN);
                    break;
                case 15:
                    Buffer.BlockCopy(imbe, 0, channel.netLDU2, 155, FneSystemBase.IMBE_BUF_LEN);
                    break;
                case 16:
                    Buffer.BlockCopy(imbe, 0, channel.netLDU2, 180, FneSystemBase.IMBE_BUF_LEN);
                    break;
                case 17:
                    Buffer.BlockCopy(imbe, 0, channel.netLDU2, 204, FneSystemBase.IMBE_BUF_LEN);
                    break;
            }

            uint srcId = sourceIdOverride ?? uint.Parse(cpgChannel.GetSourceRid(system));
            uint dstId = uint.Parse(cpgChannel.Tgid);

            FnePeer peer = fne.peer;
            RemoteCallData callData = new RemoteCallData()
            {
                SrcId = srcId,
                DstId = dstId,
                LCO = P25Defines.LC_GROUP
            };

            // make sure we have a valid stream ID
            if (channel.TxStreamId == 0)
                Log.WriteWarning($"({channel.SystemName}) P25D: Traffic *VOICE FRAME    * Stream ID not set for traffic? Shouldn't happen.");

            CryptoParams cryptoParams = new CryptoParams();
            if (encryptCall)
            {
                cryptoParams.AlgoId = cpgChannel.GetAlgoId();
                cryptoParams.KeyId = cpgChannel.GetKeyId();
                Array.Copy(channel.P25TxMi, cryptoParams.MI, P25Defines.P25_MI_LENGTH);
            }

            // send P25 LDU1
            if (channel.p25N == 8U)
            {
                // bryanb: in multi-TG architecture we cannot use the pktSeq helper singleton in the FNE peer class otherwise we won't
                //  maintain outgoing RTP packet sequences properly
                if (channel.p25SeqNo == 0U)
                    channel.pktSeq = 0;
                else
                {
                    ushort curr = channel.pktSeq;
                    ++channel.pktSeq;
                    if (channel.pktSeq > (Constants.RtpCallEndSeq - 1))
                        channel.pktSeq = 0;
                }

                Log.WriteLine($"({channel.SystemName}) P25D: Traffic *VOICE FRAME LDU1* PEER {fne.PeerId} SRC_ID {srcId} TGID {dstId} [STREAM ID {channel.TxStreamId} SEQ {channel.p25SeqNo}]");

                byte[] payload = new byte[200];
                fne.CreateP25MessageHdr((byte)P25DUID.LDU1, callData, ref payload, cryptoParams);
                fne.CreateP25LDU1Message(channel.netLDU1, ref payload, srcId, dstId, encryptCall);

                peer.SendMasterTraffic(new Tuple<byte, byte>(Constants.NET_FUNC_PROTOCOL, Constants.NET_PROTOCOL_SUBFUNC_P25), payload, channel.pktSeq, channel.TxStreamId);
            }

            // send P25 LDU2
            if (channel.p25N == 17U)
            {
                // bryanb: in multi-TG architecture we cannot use the pktSeq helper singleton in the FNE peer class otherwise we won't
                //  maintain outgoing RTP packet sequences properly
                if (channel.p25SeqNo == 0U)
                    channel.pktSeq = 0;
                else
                {
                    ushort curr = channel.pktSeq;
                    ++channel.pktSeq;
                    if (channel.pktSeq > (Constants.RtpCallEndSeq - 1))
                        channel.pktSeq = 0;
                }

                Log.WriteLine($"({channel.SystemName}) P25D: Traffic *VOICE FRAME LDU2* PEER {fne.PeerId} SRC_ID {srcId} TGID {dstId} [STREAM ID {channel.TxStreamId} SEQ {channel.p25SeqNo}]");

                byte[] payload = new byte[200];


                fne.CreateP25MessageHdr((byte)P25DUID.LDU2, callData, ref payload, cryptoParams);
                fne.CreateP25LDU2Message(channel.netLDU2, ref payload, cryptoParams);

                peer.SendMasterTraffic(new Tuple<byte, byte>(Constants.NET_FUNC_PROTOCOL, Constants.NET_PROTOCOL_SUBFUNC_P25), payload, channel.pktSeq, channel.TxStreamId);
            }

            channel.p25SeqNo++;
            channel.p25N++;
        }

        /// <summary>
        /// Completes at most one partial LDU before ending the stream. Padding uses
        /// the normal vocoder/cipher path, but never enters local playback or TAR.
        /// Forced stops discard the partial block instead of extending transmission.
        /// </summary>
        private void EndP25Transmission(ChannelBox channel, PeerSystem fne, Codeplug.Channel config,
            Codeplug.System system, uint sourceId, uint streamId, bool discardPending = false)
        {
            lock (channel.P25Sync)
            {
                if (streamId == 0 || channel.TxStreamId != streamId || channel.P25EndedStreamId == streamId)
                    return;
                try
                {
                    if (!discardPending && channel.P25FailedStreamId != streamId)
                    {
                        int pending = channel.p25N % 9;
                        if (pending != 0)
                        {
                            byte[] silence = new byte[FneSystemBase.MBE_SAMPLES_LENGTH * 2];
                            for (int i = pending; i < 9 && channel.P25FailedStreamId != streamId; i++)
                                P25EncodeAudioFrameCore(silence, fne, channel, config, system, sourceId,
                                    suppressToneDetection: true);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.WriteWarning($"P25 voice flush failed for {channel.ChannelName}: {ex.Message}");
                }
                finally
                {
                    // Fence waiting encoders even when padding or the terminator send fails.
                    channel.P25EndedStreamId = streamId;
                    channel.p25N = 0;
                    channel.ToneDetector.Reset();
                    try { fne.SendP25TDU(sourceId, uint.Parse(config.Tgid), false, streamId); }
                    catch (Exception ex)
                    {
                        // A failed network release must not skip the caller's local cleanup.
                        Log.WriteWarning($"P25 terminator failed for {channel.ChannelName}: {ex.Message}");
                    }
                }
            }
        }

        /// <summary>
        /// Helper to decode and playback P25 IMBE frames as PCM audio.
        /// </summary>
        /// <param name="ldu"></param>
        /// <param name="e"></param>
        /// <param name="system"></param>
        /// <param name="channel"></param>
        /// <param name="duid"></param>
        private void P25DecodeAudioFrame(byte[] ldu, P25DataReceivedEvent e, PeerSystem system, ChannelBox channel, string sourceSystemName, P25DUID duid = P25DUID.LDU1)
        {
            try
            {
                // decode 9 IMBE codewords into PCM samples
                for (int n = 0; n < 9; n++)
                {
                    byte[] imbe = new byte[FneSystemBase.IMBE_BUF_LEN];
                    switch (n)
                    {
                        case 0:
                            Buffer.BlockCopy(ldu, 10, imbe, 0, FneSystemBase.IMBE_BUF_LEN);
                            break;
                        case 1:
                            Buffer.BlockCopy(ldu, 26, imbe, 0, FneSystemBase.IMBE_BUF_LEN);
                            break;
                        case 2:
                            Buffer.BlockCopy(ldu, 55, imbe, 0, FneSystemBase.IMBE_BUF_LEN);
                            break;
                        case 3:
                            Buffer.BlockCopy(ldu, 80, imbe, 0, FneSystemBase.IMBE_BUF_LEN);
                            break;
                        case 4:
                            Buffer.BlockCopy(ldu, 105, imbe, 0, FneSystemBase.IMBE_BUF_LEN);
                            break;
                        case 5:
                            Buffer.BlockCopy(ldu, 130, imbe, 0, FneSystemBase.IMBE_BUF_LEN);
                            break;
                        case 6:
                            Buffer.BlockCopy(ldu, 155, imbe, 0, FneSystemBase.IMBE_BUF_LEN);
                            break;
                        case 7:
                            Buffer.BlockCopy(ldu, 180, imbe, 0, FneSystemBase.IMBE_BUF_LEN);
                            break;
                        case 8:
                            Buffer.BlockCopy(ldu, 204, imbe, 0, FneSystemBase.IMBE_BUF_LEN);
                            break;
                    }

                    //Log.Logger.Debug($"Decoding IMBE buffer: {FneUtils.HexDump(imbe)}");

                    short[] samples = new short[FneSystemBase.MBE_SAMPLES_LENGTH];

                    if (!channel.ReceiveCrypto.Process(imbe, duid))
                        continue;

                    // do we have the external vocoder library?
                    if (channel.ExternalVocoderEnabled)
                    {
                        if (channel.ExtFullRateVocoder == null)
                            channel.ExtFullRateVocoder = new AmbeVocoder(true);

                        channel.p25Errs = channel.ExtFullRateVocoder.decode(imbe, out samples);
                    }
                    else
                        channel.p25Errs = channel.Decoder.decode(imbe, samples);

                    if (samples != null)
                    {
                        Log.WriteLine($"P25D: Traffic *VOICE FRAME    * PEER {e.PeerId} SRC_ID {e.SrcId} TGID {e.DstId} VC{n} [STREAM ID {e.StreamId}]");

                        UpdateVolumeMeterFromSamples(channel, samples, VolumeMeterSource.RadioRx);

                        int pcmIdx = 0;
                        byte[] pcmData = new byte[samples.Length * 2];
                        for (int i = 0; i < samples.Length; i++)
                        {
                            pcmData[pcmIdx] = (byte)(samples[i] & 0xFF);
                            pcmData[pcmIdx + 1] = (byte)((samples[i] >> 8) & 0xFF);
                            pcmIdx += 2;
                        }

                        if (!ShouldMuteRxPlayback())
                            audioManager.AddTalkgroupStream(channel.AudioOutputKey, pcmData);
                        AppendTarRxAudio(sourceSystemName, channel.DstId, e.StreamId, pcmData);
                        patchManager.HandleAudio(sourceSystemName, e.DstId.ToString(), e.StreamId, e.SrcId, pcmData);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.WriteLine($"Audio Decode Exception: {ex.Message}");
                Log.StackTrace(ex, false);
            }
        }

        /// <summary>
        /// Event handler used to process incoming P25 data.
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        public void P25DataReceived(string sourceSystemName, P25DataReceivedEvent e, DateTime pktTime)
        {
            if (e.CallType != CallType.GROUP || e.Data == null || e.Data.Length < 24 ||
                e.StreamId == 0 || e.Data[23] < 24 || e.Data[23] > e.Data.Length)
                return;
            try
            {
            uint sysId = (uint)((e.Data[11U] << 8) | (e.Data[12U] << 0));
            uint netId = FneUtils.Bytes3ToUInt32(e.Data, 16);
            byte control = e.Data[14U];

            byte len = e.Data[23];
            byte[] data = new byte[len];
            for (int i = 24; i < len; i++)
                data[i - 24] = e.Data[i];

            bool terminator = e.DUID == P25DUID.TDU || e.DUID == P25DUID.TDULC;
            if (!terminator)
            {
                if (e.DUID != P25DUID.LDU1 && e.DUID != P25DUID.LDU2)
                    return;
                int[] offsets = { 0, 22, 36, 53, 70, 87, 104, 121, 138 };
                int firstTag = e.DUID == P25DUID.LDU1 ? 0x62 : 0x6B;
                if (len < 178 || offsets.Where((offset, index) => data[offset] != firstTag + index).Any())
                    return;
            }

            Dispatcher.Invoke(() =>
            {
                try
                {
                foreach (ChannelBox channel in selectedChannelsManager.GetSelectedChannels())
                {
                    if (channel.IsLocalPlayback)
                        continue;

                    Codeplug.System system = Codeplug.GetSystemForChannel(channel.ConfiguredChannel);
                    Codeplug.Channel cpgChannel = channel.ConfiguredChannel;

                    if (system == null || cpgChannel == null)
                    {
                        Log.WriteWarning($"{channel.ChannelName} could not be resolved while processing P25 RX traffic. {ERR_INVALID_CODEPLUG}.");
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(sourceSystemName) &&
                        !ResourceIdentity.SystemMatches(system?.Name, sourceSystemName))
                        continue;

                    if (cpgChannel.GetChannelMode() != Codeplug.ChannelMode.P25)
                        continue;

                    bool encrypted = false;

                    PeerSystem handler = fneSystemManager.GetFneSystem(system.Name);

                    if (!channel.IsEnabled)
                        continue;

                    if (cpgChannel.Tgid != e.DstId.ToString())
                        continue;

                    if (patchManager.IsPatchedTransmitStream(system.Name, cpgChannel.Tgid, e.StreamId))
                        continue;

                    if (channel.IsOperatorTransmitting)
                        continue;

                    if (e.DUID == P25DUID.TSDU || e.DUID == P25DUID.PDU)
                        continue;

                    string statusKey = ResourceIdentity.Build(system.Name, cpgChannel.Tgid);
                    if (!systemStatuses.ContainsKey(statusKey))
                        systemStatuses[statusKey] = new SlotStatus();

                    if (channel.Decoder == null)
                        channel.Decoder = new MBEDecoder(MBE_MODE.IMBE_88BIT);

                    SlotStatus slot = systemStatuses[statusKey];

                    // is the Rx stream ID being Rx'ed on another copy of this same resource?
                    bool duplicateRx = selectedChannelsManager.GetSelectedChannels().Any(other =>
                        other.InternalID != channel.InternalID &&
                        other.RxStreamId > 0 &&
                        other.RxStreamId == e.StreamId &&
                        ChannelMatchesResource(other, system.Name, cpgChannel.Tgid));

                    // is this duplicate traffic?
                    if (((channel.PeerId > 0 && channel.RxStreamId > 0) && (e.PeerId != channel.PeerId && e.StreamId == channel.RxStreamId)) || duplicateRx)
                    {
                        Log.WriteLine($"({system.Name}) P25D: Traffic *IGNORE DUP TRAF* PEER {e.PeerId} CALL_START PEER ID {channel.PeerId} SYS {system.Name} SRC_ID {e.SrcId} TGID {e.DstId} ALGID {channel.algId} KID {channel.kId} [STREAM ID {e.StreamId}]");
                        continue;
                    }

                    // is the Rx stream ID any of our Tx stream IDs?
                    bool hasMatchingTxStream = selectedChannelsManager.GetSelectedChannels().Any(other =>
                        other.TxStreamId > 0 &&
                        other.TxStreamId == e.StreamId &&
                        ChannelMatchesResource(other, system.Name, cpgChannel.Tgid));

                    // if we have a count of Tx channels this means we're sourcing traffic for the incoming stream ID
                    if (hasMatchingTxStream)
                    {
                        Log.WriteLine($"({system.Name}) P25D: Traffic *IGNORE TX TRAF * PEER {e.PeerId} CALL_START PEER ID {channel.PeerId} SYS {system.Name} SRC_ID {e.SrcId} TGID {e.DstId} ALGID {channel.algId} KID {channel.kId} [STREAM ID {e.StreamId}]");
                        continue;
                    }

                    ReceiveCallState.Transition transition = channel.RxCall.Evaluate(e.PeerId, e.StreamId,
                        e.SrcId, terminator, allowSourceUpdate: false);
                    if (transition == ReceiveCallState.Transition.Ignore)
                        continue;
                    if (transition == ReceiveCallState.Transition.End)
                    {
                        TimeSpan duration = pktTime - slot.RxStart;
                        EndReceiveCall(channel, system, cpgChannel, slot, pktTime);
                        Log.WriteLine($"({system.Name}) P25D: Traffic *CALL END       * SRC_ID {e.SrcId} TGID {e.DstId} DUR {duration} [STREAM ID {e.StreamId}]");
                        continue;
                    }

                    bool isNewCallStream = transition == ReceiveCallState.Transition.Start || !channel.IsReceiving;
                    if (isNewCallStream && channel.RxStreamId != 0)
                        EndReceiveCall(channel, system, cpgChannel, slot, pktTime);
                    channel.RxCall.Accept(e.PeerId, e.StreamId, e.SrcId);
                    channel.LastPktTime = pktTime;
                    if (isNewCallStream)
                    {
                        channel.ReceiveCrypto.Reset();
                        channel.algId = 0;
                        channel.kId = 0;
                        Array.Clear(channel.mi);
                    }

                    // HDU crypto applies to this LDU1; preserve its MI through call startup.
                    bool hasHdu = e.DUID == P25DUID.LDU1 && e.Data.Length >= 193 && e.Data[180] == P25Defines.P25_FT_HDU_VALID;
                    if (hasHdu)
                    {
                        channel.algId = e.Data[181];
                        channel.kId = (ushort)((e.Data[182] << 8) | e.Data[183]);
                        Array.Copy(e.Data, 184, channel.mi, 0, P25Defines.P25_MI_LENGTH);
                        PrepareP25Receive(channel, system.Name);
                        encrypted = channel.algId != P25Defines.P25_ALGO_UNENCRYPT;
                    }

                    string alias = TryResolveSubscriberAlias(system, (int)e.SrcId);
                    bool isConsoleRid = IsConsoleSourceRid(system, e.SrcId);

                    // is this a new call stream?
                    if (isNewCallStream && ((e.DUID != P25DUID.TDU) && (e.DUID != P25DUID.TDULC)))
                    {
                        patchManager.HandleCallStart(system.Name, cpgChannel.Tgid, e.StreamId, e.SrcId);

                        channel.IsReceiving = true;
                        channel.IsReceivingEncrypted = encrypted;
                        channel.PeerId = e.PeerId;
                        channel.RxStreamId = e.StreamId;
                        channel.RxHistory = null;
                        
                        // Update tab audio indicator
                        Dispatcher.Invoke(() => UpdateTabAudioIndicatorForChannel(channel));

                        slot.RxStart = pktTime;
                        Log.WriteLine($"({system.Name}) P25D: Traffic *CALL START     * PEER {e.PeerId} SYS {system.Name} SRC_ID {e.SrcId} TGID {e.DstId} ALGID {channel.algId} KID {channel.kId} [STREAM ID {e.StreamId}]");

                        // make channel enc parameters sane
                        if (!hasHdu && channel.algId == 0 && channel.kId == 0)
                            channel.algId = P25Defines.P25_ALGO_UNENCRYPT;

                        Task<TarRecordingMetadata> recording = BeginTarRxRecording(
                            system,
                            cpgChannel,
                            e.StreamId,
                            e.SrcId,
                            alias,
                            channel.algId != P25Defines.P25_ALGO_UNENCRYPT,
                            DescribeP25EncryptionAlgorithm(channel.algId),
                            channel.kId > 0 ? channel.kId : null,
                            pktTime);

                        if (!isConsoleRid)
                        {
                            channel.RxHistory = new ReceivedCallHistory(e.StreamId,
                                callHistoryWindow.AddCall(cpgChannel.Name, (int)e.SrcId, (int)e.DstId, alias, DateTime.Now.ToString("HH:mm:ss"), recording),
                                channel.AddCall(cpgChannel.Name, (int)e.SrcId, (int)e.DstId, alias, DateTime.Now.ToString("HH:mm:ss"), recording));
                        }
                        channel.RxHistory?.SetActive(encrypted);

                        if (channel.algId != P25Defines.P25_ALGO_UNENCRYPT)
                            Log.WriteLine($"({system.Name}) P25D: Traffic *CALL ENC PARMS * PEER {e.PeerId} SYS {system.Name} SRC_ID {e.SrcId} TGID {e.DstId} ALGID {channel.algId} KID {channel.kId} [STREAM ID {e.StreamId}]");
                    }

                    channel.RxHistory?.UpdateSource(e.StreamId, (int)e.SrcId, alias);
                    if (channel.IsReceiving && channel.RxStreamId == e.StreamId && !isConsoleRid)
                        channel.LastSrcId = string.IsNullOrEmpty(alias) ? "Last ID: " + e.SrcId : "Last: " + alias;

                    // reset the channel state if we're not Rx
                    if (!channel.IsReceiving)
                    {
                        channel.VolumeMeterLevel = 0;
                        continue;
                    }

                    // do background updates here -- this catches late entry
                    channel.IsReceivingEncrypted = channel.algId != P25Defines.P25_ALGO_UNENCRYPT;

                    byte[] newMI = new byte[P25Defines.P25_MI_LENGTH];
                    int count = 0;

                    switch (e.DUID)
                    {
                        case P25DUID.LDU1:
                            {
                                // The '62', '63', '64', '65', '66', '67', '68', '69', '6A' records are LDU1
                                if ((data[0U] == 0x62U) && (data[22U] == 0x63U) &&
                                    (data[36U] == 0x64U) && (data[53U] == 0x65U) &&
                                    (data[70U] == 0x66U) && (data[87U] == 0x67U) &&
                                    (data[104U] == 0x68U) && (data[121U] == 0x69U) &&
                                    (data[138U] == 0x6AU))
                                {
                                    // The '62' record - IMBE Voice 1
                                    Buffer.BlockCopy(data, count, channel.netLDU1, 0, 22);
                                    count += 22;

                                    // The '63' record - IMBE Voice 2
                                    Buffer.BlockCopy(data, count, channel.netLDU1, 25, 14);
                                    count += 14;

                                    // The '64' record - IMBE Voice 3 + Link Control
                                    Buffer.BlockCopy(data, count, channel.netLDU1, 50, 17);
                                    byte serviceOptions = data[count + 3];
                                    PrepareP25Ldu1Receive(channel, serviceOptions);
                                    count += 17;

                                    // The '65' record - IMBE Voice 4 + Link Control
                                    Buffer.BlockCopy(data, count, channel.netLDU1, 75, 17);
                                    count += 17;

                                    // The '66' record - IMBE Voice 5 + Link Control
                                    Buffer.BlockCopy(data, count, channel.netLDU1, 100, 17);
                                    count += 17;

                                    // The '67' record - IMBE Voice 6 + Link Control
                                    Buffer.BlockCopy(data, count, channel.netLDU1, 125, 17);
                                    count += 17;

                                    // The '68' record - IMBE Voice 7 + Link Control
                                    Buffer.BlockCopy(data, count, channel.netLDU1, 150, 17);
                                    count += 17;

                                    // The '69' record - IMBE Voice 8 + Link Control
                                    Buffer.BlockCopy(data, count, channel.netLDU1, 175, 17);
                                    count += 17;

                                    // The '6A' record - IMBE Voice 9 + Low Speed Data
                                    Buffer.BlockCopy(data, count, channel.netLDU1, 200, 16);
                                    count += 16;

                                    // decode 9 IMBE codewords into PCM samples
                                    EnsureTarRxRecording(
                                        system,
                                        cpgChannel,
                                        channel,
                                        e.PeerId,
                                        e.StreamId,
                                        e.SrcId,
                                        alias,
                                        channel.algId != P25Defines.P25_ALGO_UNENCRYPT,
                                        DescribeP25EncryptionAlgorithm(channel.algId),
                                        channel.kId > 0 ? channel.kId : null,
                                        pktTime,
                                        "P25 LDU1 voice frame");
                                    P25DecodeAudioFrame(channel.netLDU1, e, handler, channel, system.Name);
                                }
                            }
                            break;
                        case P25DUID.LDU2:
                            {
                                byte previousAlgorithm = channel.algId;
                                ushort previousKeyId = channel.kId;
                                // The '6B', '6C', '6D', '6E', '6F', '70', '71', '72', '73' records are LDU2
                                if ((data[0U] == 0x6BU) && (data[22U] == 0x6CU) &&
                                    (data[36U] == 0x6DU) && (data[53U] == 0x6EU) &&
                                    (data[70U] == 0x6FU) && (data[87U] == 0x70U) &&
                                    (data[104U] == 0x71U) && (data[121U] == 0x72U) &&
                                    (data[138U] == 0x73U))
                                {
                                    // The '6B' record - IMBE Voice 10
                                    Buffer.BlockCopy(data, count, channel.netLDU2, 0, 22);
                                    count += 22;

                                    // The '6C' record - IMBE Voice 11
                                    Buffer.BlockCopy(data, count, channel.netLDU2, 25, 14);
                                    count += 14;

                                    // The '6D' record - IMBE Voice 12 + Encryption Sync
                                    Buffer.BlockCopy(data, count, channel.netLDU2, 50, 17);
                                    newMI[0] = data[count + 1];
                                    newMI[1] = data[count + 2];
                                    newMI[2] = data[count + 3];
                                    count += 17;

                                    // The '6E' record - IMBE Voice 13 + Encryption Sync
                                    Buffer.BlockCopy(data, count, channel.netLDU2, 75, 17);
                                    newMI[3] = data[count + 1];
                                    newMI[4] = data[count + 2];
                                    newMI[5] = data[count + 3];
                                    count += 17;

                                    // The '6F' record - IMBE Voice 14 + Encryption Sync
                                    Buffer.BlockCopy(data, count, channel.netLDU2, 100, 17);
                                    newMI[6] = data[count + 1];
                                    newMI[7] = data[count + 2];
                                    newMI[8] = data[count + 3];
                                    count += 17;

                                    // The '70' record - IMBE Voice 15 + Encryption Sync
                                    Buffer.BlockCopy(data, count, channel.netLDU2, 125, 17);
                                    channel.algId = data[count + 1];                                    // Algorithm ID
                                    channel.kId = (ushort)((data[count + 2] << 8) | data[count + 3]);   // Key ID
                                    count += 17;

                                    // The '71' record - IMBE Voice 16 + Encryption Sync
                                    Buffer.BlockCopy(data, count, channel.netLDU2, 150, 17);
                                    count += 17;

                                    // The '72' record - IMBE Voice 17 + Encryption Sync
                                    Buffer.BlockCopy(data, count, channel.netLDU2, 175, 17);
                                    count += 17;

                                    // The '73' record - IMBE Voice 18 + Low Speed Data
                                    Buffer.BlockCopy(data, count, channel.netLDU2, 200, 16);
                                    count += 16;

                                    if (channel.p25Errs > 0) // temp, need to actually get errors I guess
                                        P25Crypto.CycleP25Lfsr(channel.mi);
                                    else
                                        Array.Copy(newMI, channel.mi, P25Defines.P25_MI_LENGTH);

                                    // Clear late entry needs no MI. Encrypted LDU2 carries
                                    // the next pair's MI, so retain its existing preparation order.
                                    if (channel.algId != previousAlgorithm || channel.kId != previousKeyId)
                                        channel.ReceiveCrypto.Reset();
                                    if (channel.algId == P25Defines.P25_ALGO_UNENCRYPT)
                                        channel.ReceiveCrypto.Prepare(channel.algId, 0, channel.mi, null);

                                    // decode 9 IMBE codewords into PCM samples
                                    EnsureTarRxRecording(
                                        system,
                                        cpgChannel,
                                        channel,
                                        e.PeerId,
                                        e.StreamId,
                                        e.SrcId,
                                        alias,
                                        channel.algId != P25Defines.P25_ALGO_UNENCRYPT,
                                        DescribeP25EncryptionAlgorithm(channel.algId),
                                        channel.kId > 0 ? channel.kId : null,
                                        pktTime,
                                        "P25 LDU2 voice frame");
                                    P25DecodeAudioFrame(channel.netLDU2, e, handler, channel, system.Name, P25DUID.LDU2);
                                }
                            }
                            break;
                    }

                    channel.IsReceivingEncrypted = channel.algId != P25Defines.P25_ALGO_UNENCRYPT;
                    channel.RxHistory?.UpdateEncryption(e.StreamId, channel.IsReceivingEncrypted, channel.kId);
                    channel.RxHistory?.SetActive(channel.IsReceivingEncrypted);
                    // LDU2 carries the MI for the next pair. Do not restart crypto after LDU1.
                    if (e.DUID == P25DUID.LDU2)
                        PrepareP25Receive(channel, system.Name);

                    slot.RxRFS = e.SrcId;
                    slot.RxType = e.FrameType;
                    slot.RxTGId = e.DstId;
                    slot.RxTime = pktTime;
                    slot.RxStreamId = e.StreamId;

                }
                }
                catch (Exception ex)
                {
                    Log.WriteError($"P25 RX dispatch exception: {ex.Message}");
                    Log.StackTrace(ex, false);
                }
            });
            }
            catch (Exception ex)
            {
                Log.WriteError($"P25 RX handler exception: {ex.Message}");
                Log.StackTrace(ex, false);
            }
        }

        /// <summary>Only explicit clear signaling may open audio before crypto synchronization.</summary>
        private static void PrepareP25Ldu1Receive(ChannelBox channel, byte serviceOptions)
        {
            if ((serviceOptions & 0x40) != 0)
            {
                if (channel.algId == P25Defines.P25_ALGO_UNENCRYPT)
                {
                    channel.algId = 0;
                    channel.kId = 0;
                    channel.ReceiveCrypto.Reset();
                }
            }
            else if (channel.algId == P25Defines.P25_ALGO_UNENCRYPT)
            {
                channel.kId = 0;
                channel.ReceiveCrypto.Prepare(channel.algId, 0, channel.mi, null);
            }
        }

        private void PrepareP25Receive(ChannelBox channel, string systemName)
        {
            byte[] key = null;
            try
            {
                TryGetTrafficKey(systemName, channel.algId, channel.kId, out key);
                channel.ReceiveCrypto.Prepare(channel.algId, channel.kId, channel.mi, key);
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                channel.ReceiveCrypto.Reset();
                Log.WriteWarning($"({systemName}) Cannot use P25 RX key ALGID {channel.algId} KID {channel.kId}; audio muted.");
            }
            finally
            {
                if (key != null)
                    System.Security.Cryptography.CryptographicOperations.ZeroMemory(key);
            }
        }
    } // public partial class MainWindow : Window
} // namespace dvmconsole

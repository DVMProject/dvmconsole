// SPDX-License-Identifier: AGPL-3.0-only
/**
* Digital Voice Modem - Desktop Dispatch Console
* AGPLv3 Open Source. Use is subject to license terms.
* DO NOT ALTER OR REMOVE COPYRIGHT NOTICES OR THIS FILE HEADER.
*
* @package DVM / Desktop Dispatch Console
* @license AGPLv3 License (https://opensource.org/licenses/AGPL-3.0)
*
*   Copyright (C) 2026 DVMProject Authors
*   Copyright (C) 2026 Lorenzo L. Romero, K2LLR
*
*/

using System.IO;

namespace dvmconsole
{
    /// <summary>
    /// A raw P25 alert tone capture: P25 Phase 1 full-rate IMBE voice codewords, stored as 11 bytes
    /// per 20 ms voice frame in air order with no header. Each block holds the 88 IMBE information bits
    /// with FEC removed, packed MSB first (c0-c3 12 bits, c4-c6 11 bits, c7 7 bits), which is the
    /// layout the P25 encoder produces and the LDU builder takes. P25 channels transmit the codewords
    /// unchanged; <see cref="Pcm"/> is their decoded audio, for local monitoring, the volume meter and
    /// channels in other modes.
    /// </summary>
    internal sealed class P25CapturedTone
    {
        /// <summary>File extension of a raw P25 capture, without the dot.</summary>
        public const string FILE_EXTENSION = "imbe";

        /// <summary>Longest capture accepted, in seconds.</summary>
        public const int MAX_SECONDS = 600;

        private const int FRAME_MS = 20;

        /// <summary>Size of a capture of <see cref="MAX_SECONDS"/>, in bytes.</summary>
        private const long MAX_BYTES = (long)MAX_SECONDS * 1000 / FRAME_MS * FneSystemBase.IMBE_BUF_LEN;

        /// <summary>One <see cref="FneSystemBase.IMBE_BUF_LEN"/>-byte codeword per 20 ms frame.</summary>
        public byte[][] Codewords { get; }

        /// <summary>
        /// Decoded 8 kHz, mono, 16-bit little-endian PCM, <see cref="MainWindow.PCM_SAMPLES_LENGTH"/>
        /// bytes per codeword, in the same order.
        /// </summary>
        public byte[] Pcm { get; }

        private P25CapturedTone(byte[][] codewords, byte[] pcm)
        {
            Codewords = codewords;
            Pcm = pcm;
        }

        /// <summary>
        /// Whether <paramref name="filePath"/> names a raw P25 capture (by its extension).
        /// </summary>
        /// <param name="filePath">Alert tone file path.</param>
        public static bool IsCaptureFile(string filePath)
        {
            return !string.IsNullOrWhiteSpace(filePath) &&
                string.Equals(Path.GetExtension(filePath), "." + FILE_EXTENSION, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Splits a capture into codewords.
        /// </summary>
        /// <param name="data">The capture file's contents.</param>
        /// <returns>The codewords, in order.</returns>
        /// <exception cref="InvalidOperationException">The data is empty, not a whole number of
        /// frames, or longer than <see cref="MAX_SECONDS"/>.</exception>
        public static byte[][] SplitCodewords(byte[] data)
        {
            if (data == null || data.Length == 0)
                throw new InvalidOperationException("The P25 tone capture is empty.");
            if (data.Length % FneSystemBase.IMBE_BUF_LEN != 0)
                throw new InvalidOperationException($"The P25 tone capture must be a whole number of {FneSystemBase.IMBE_BUF_LEN}-byte IMBE frames.");

            int frameCount = data.Length / FneSystemBase.IMBE_BUF_LEN;
            if (data.Length > MAX_BYTES)
                throw TooLong();

            byte[][] codewords = new byte[frameCount][];
            for (int i = 0; i < frameCount; i++)
            {
                codewords[i] = new byte[FneSystemBase.IMBE_BUF_LEN];
                Buffer.BlockCopy(data, i * FneSystemBase.IMBE_BUF_LEN, codewords[i], 0, FneSystemBase.IMBE_BUF_LEN);
            }

            return codewords;
        }

        /// <summary>
        /// Reads a capture and decodes it with the built-in IMBE decoder.
        /// </summary>
        /// <param name="filePath">Path of the .imbe file.</param>
        /// <param name="cancellationToken">Checked between frames while decoding.</param>
        /// <returns>The capture's codewords and decoded audio.</returns>
        /// <exception cref="InvalidOperationException">The file is not a valid capture.</exception>
        /// <exception cref="OperationCanceledException">Cancelled while decoding.</exception>
        public static P25CapturedTone Load(string filePath, CancellationToken cancellationToken = default)
        {
            // refuse an oversized file before reading it into memory
            if (new FileInfo(filePath).Length > MAX_BYTES)
                throw TooLong();

            byte[][] codewords = SplitCodewords(File.ReadAllBytes(filePath));
            byte[] pcm = new byte[codewords.Length * MainWindow.PCM_SAMPLES_LENGTH];
            short[] samples = new short[FneSystemBase.MBE_SAMPLES_LENGTH];

            using (MBEDecoder decoder = new MBEDecoder(MBE_MODE.IMBE_88BIT))
            {
                for (int i = 0; i < codewords.Length; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    // decode a copy: the codewords must reach the network exactly as captured
                    byte[] codeword = (byte[])codewords[i].Clone();
                    Array.Clear(samples, 0, samples.Length);
                    decoder.decode(codeword, samples);

                    int offset = i * MainWindow.PCM_SAMPLES_LENGTH;
                    for (int s = 0; s < samples.Length; s++)
                    {
                        pcm[offset + s * 2] = (byte)(samples[s] & 0xFF);
                        pcm[offset + s * 2 + 1] = (byte)((samples[s] >> 8) & 0xFF);
                    }
                }
            }

            return new P25CapturedTone(codewords, pcm);
        }

        private static InvalidOperationException TooLong()
        {
            return new InvalidOperationException($"The P25 tone capture is longer than {MAX_SECONDS / 60} minutes.");
        }
    } // internal sealed class P25CapturedTone
} // namespace dvmconsole

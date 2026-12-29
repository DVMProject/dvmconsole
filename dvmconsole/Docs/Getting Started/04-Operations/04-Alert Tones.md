# Alert Tones

The console supports built-in and custom alert tones.

Alert tones provide paging, alerts, and channel hold tones.

---

# Sending Alert Tones

Toolbar alert tone buttons send configured alert audio to the appropriate selected or primary resource depending on the current workflow.

Alert tone transmit still uses the configured resource, system, talkgroup, mode, and validation rules.

If the target TG is unavailable on the connected FNE, the console blocks the action and shows:

```
Target TG unavailable on FNE
```

---

# Channel Hold

Enable the channel marker/hold control on each selected resource that needs a repeating hold tone. Multiple resources can be held at once; each 10-second cycle sends their tones together instead of waiting for one resource to finish before starting the next.

Busy, receiving, disabled, and RX-only resources are skipped. Turning hold off on one resource stops its tone without clearing hold on the others. Hold cycles do not clear your selected alert-tone group targets.

---

# Alert Tone Manager

Open from:

```
Tones > Manage Custom Alert Tones
```

The Alert Tone Manager lets you:

- view custom alert tones
- add a new alert tone
- rename an alert tone
- replace the backing audio file
- place a tone on multiple main and Toneboard tabs
- schedule one-time or recurring timed announcements
- delete a custom alert tone
- save changes without closing the manager

Changes are saved through the normal settings system.

---

# Timed Announcements

The Timed Announcements tab lets a custom alert tone play automatically on a specific resource.

Each scheduled announcement stores:

- enabled/disabled state
- alert tone
- target resource
- one-time or recurring mode
- next run time using the PC's local time
- repeat interval in minutes for recurring announcements

One-time announcements disable themselves after they run. Recurring announcements advance to the next future run time after each send.

The target is saved with its system, talkgroup, mode, and DMR timeslot. Announcements saved by older versions only have the system and talkgroup. Console fills in the rest when only one channel uses that talkgroup, counting RX-only channels. If more than one does, or the saved channel changed or became RX-only while another can transmit, the announcement is skipped and a popup asks you to choose the resource again. The same applies to announcements imported from an older settings file, because their channel may no longer be in the codeplug. QCII and DTMF presets save their target the same way, and show no target until you choose one.

Double-click **Next Run** and enter `yyyy-MM-dd HH:mm` using 24-hour local time (for example, `2026-10-01 14:30`). Press Enter or leave the field to finish editing, then click **Save**. Invalid dates or times are highlighted and must be corrected before saving.

---

# Audio File Requirements

Alert tone audio files must be compatible with the console audio pipeline.

The console validates alert tone files when sending and expects:

- PCM
- 16-bit
- mono
- 8000 Hz

If a file does not match, the console displays an error.

---

# Raw P25 Captures

A custom alert tone can also be a raw P25 capture: a `.imbe` file of P25 Phase 1 full-rate IMBE voice codewords. P25 resources transmit these codewords as they are, without decoding and re-encoding them, so the tone sounds exactly as stored in the file. Add it in the Alert Tone Manager the same way as a WAV file.

A `.imbe` file has:

- 11 bytes per 20 ms voice frame, in air order
- no header
- the 88 IMBE information bits of each frame, with FEC removed, packed MSB first (c0-c3 12 bits each, c4-c6 11 bits each, c7 7 bits)

The file length must be a whole number of 11-byte frames, up to 10 minutes. The codewords must be clear (unencrypted): the console sends them as they are, so encrypted codewords play back as noise.

Raw P25 captures appear as blue alert tone widgets with a square-wave mark in the corner, instead of green.

When sent:

- P25 resources transmit the file's codewords unchanged instead of re-encoding audio. The console supplies the source ID, talkgroup and stream, and encrypts the codewords when the resource transmits encrypted.
- DMR, NXDN and analog resources transmit the capture's decoded audio.
- Local playback and the volume meter use the decoded audio, adjusted to the same level as WAV alert tones. The file itself is never changed.
- The same lead-in and tail silence as WAV alert tones is added.

---

# Deleting Alert Tones

Deleting a custom alert tone removes it from:

- the manager list
- the UI
- saved settings
- saved tab assignment and related custom tone state

Use the confirmation prompt to avoid accidental removal.

---

# Toneboard and Tab Assignment

Click **Toneboard** next to the six toolbar tones, or open **Tones > Toneboard**. The board stays open while you use Console. Its bell buttons transmit to the same targets as the main window. They are not a local preview.

In **Manage Custom Alert Tones**, check one or more **Main tabs** or **Toneboard tabs** for each tone. For a board-only tone, clear the main tabs. To create a group, select a tone, enter a new tab name and click **Add to selected tone**. Tabs appear when they contain tones or pages.

Right-click either selector and choose **Fill Up** or **Fill Down** to replace that column's assignments in all rows above or below. Click **Save** to apply your changes.

Main-window copies can be positioned independently. They share one name, file and set of timed announcements. Hover over a shortened name to read it in full.

## One-click pages

With a codeplug open, click **Add page**, enter a button label and choose a tab or type a new tab name.

- **QCII / DTMF:** Choose a saved preset and a fixed resource. Create presets under **Tones > QCII** or **Tones > DTMF**. Changes to the preset's tones carry over, but its default target does not. Only the saved resource transmits, even when other resources or groups are armed. Enable that resource before paging.
- **RID:** Choose one system and enter one decimal radio ID or a comma-separated group, such as **101, 102, 103**. Console checks the entire list before sending, skips duplicate IDs and pages each radio in order. If a send fails, Console stops and reports the affected RID.

**Save** adds the card without transmitting. Hover over it to check the destination. **Clicking the button below the label sends the page immediately.** An **RID (3)** button pages three radios. Right-click the card to edit or remove it without sending. Removing a card does not delete its preset.

Pages are saved in your profile for the current codeplug path. If a preset or destination disappears, edit the button to select a replacement. Console will not substitute another target.

---

# Operational Notes

- Alert tone playback is local and transmitted over the selected target path when sent.
- Alert tone sends do not bypass talkgroup validation.
- If an alert tone is renamed, the display name shown in the UI updates and persists after restart.
- If the backing file is replaced, verify the new file uses the required audio format, or is a valid raw P25 capture.

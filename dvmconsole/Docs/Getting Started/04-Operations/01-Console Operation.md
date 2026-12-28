# Console Operation

This page covers common tasks on the main console.

For a VM without audio devices, launch `DVMConsole.exe -noaudio`. The window,
network patches, scheduled announcements, and TAR recording remain available;
microphone PTT and local playback are disabled. Saved audio settings are unchanged.
Keep the Windows session signed in and the machine awake. Locking or disconnecting
RDP is supported; signing out or an automatic session-logoff policy closes Console.

---

# Keyboard Shortcuts

These shortcuts work in the main Console window, not globally like PTT keybinds.

- `Esc`: Release All PTT. If drawing a region or picking a PTT resource, Esc cancels that operation first.
- `Ctrl+1` through `Ctrl+9`: switch to the corresponding tab in the visible tab strip.
- `Ctrl+O`, `Ctrl+R`, `Ctrl+W`: open, reload, or close a codeplug.
- `Ctrl+G`: Groups. `Ctrl+T`: Toneboard.
- `Ctrl+H`: Event History. `Ctrl+L`: Debug Logs.

---

# Selecting Resources

Click a resource card to select or deselect it.

Selected resources are monitored locally. If a receiving resource is deselected while active, local monitoring for that resource stops and the card RX state is cleared.

When the same system/TG is placed on multiple tabs, every selected copy shows RX
activity and has its own local call history. Matching copies share one audio
stream, TAR recording, and Event History entry. Deselecting one copy does not
interrupt another selected copy. Different modes and DMR timeslots are not copies
of the same receive resource.

Use **Select All/Unselect All** from the toolbar to quickly toggle selected resources.

---

# Resource Card Sizes

Resource card size is defined in the codeplug with `card_size`.

Supported sizes:

- `small`: compact status/PTT card. Volume, alert tone select, channel marker, and call history buttons are hidden.
- `normal`: default card size.
- `large`: larger card with larger text and controls.

If `card_size` is omitted, the console uses `normal`.

---

# PTT

Use a resource card PTT button to transmit on that resource.

The console supports normal press-and-hold PTT and toggle PTT mode.

Toggle PTT mode is controlled by:

```
Settings > Toggle Push To Talk Mode
```

Toggle PTT is off by default. If changed, the preference is saved.

---

# Selectable TX Protection

Some P25 and NXDN secure-capable resources, and analog resources with a configured voice-inversion code, may show **SELECT** in the card text area. DMR encryption is unavailable in this build; configured encrypted DMR transmit is rejected rather than silently sent in the clear.

Click **SELECT** to toggle that resource between protected and clear console transmit. The choice is saved by system/talkgroup and restored on the next startup. Analog voice inversion is not encryption, uses no FNE key, and cannot signal its on/off state to receivers. On an analog resource, SELECT also controls local RX decoding from the next call; both consoles must select the same mode to hear clear audio.

If the resource does not show **SELECT**, transmit protection is fixed by the codeplug.

---

# Global PTT

Global PTT keys the current primary selected channel.

If no green primary channel is selected, global PTT does nothing. This applies to the toolbar, keyboard, and GPIO PTT 1; old all-channel settings are ignored. Use an explicit multi-select or patch group when you need to transmit to multiple resources.

## PTT Keybinds

Open **Settings > PTT Keybinds** to configure five single-key shortcuts:

- **1 / Green:** the existing Ctrl + left-click primary-resource selection.
- **2 / Blue, 3 / Amber, 4 / Violet, 5 / Cyan:** one fixed codeplug resource per shortcut.

Colors belong to the slots and cannot be changed. Fixed bindings appear as colored resource borders. Green takes precedence when the primary selection overlaps a fixed binding; moving the primary selection restores its fixed color. There are no extra labels on the cards.

Each shortcut needs a unique key, and each resource can have only one fixed binding. Resources are identified by system, talkgroup, mode, and DMR timeslot, not their display name. Fixed assignments are saved in the user profile separately for each codeplug path. A missing resource does not fall back to another target.

Bindings honor the existing hold/toggle PTT setting, resource selection, RX-only restrictions, and transmit timeout. Grey/off resources are not keyed automatically. Releasing one key or mouse input does not end a call still held by another input. Changing the primary selection while a key is held does not change the targets of that press.

Use **Click to edit** beside a fixed slot, then click the desired resource card on the console. The editor returns with that resource assigned; tabs can be switched while picking. The pick does not enable the card, transmit, or change the green selection. **Esc** cancels the pick and keeps the previous assignment.

A PTT key pressed while **Ctrl**, **Alt**, or **Win** is held is ignored, so shortcuts such as Ctrl+C do not key up. A modifier can still be a PTT key itself, and holding it does not block the other PTT keys.

Keyboard PTT is suspended throughout editing and resource picking. Use **Set Key** to capture a key, **Esc** to cancel capture, **Clear** to disable a slot, and **Save** to apply. Cancelling the editor discards unsaved changes. Existing global shortcuts remain in slot 1 without a settings migration.

---

# Transmit Tail

When PTT is released, the console briefly holds transmit before sending call-end signaling.

This short de-key tail helps prevent clipped final syllables and final voice frames.

The tail affects the real transmit path, not only the UI.

---

# Talkgroup Validation

When a user tries to transmit or use a talkgroup, the console checks the active talkgroup rules received from the connected FNE.

If the talkgroup is unavailable on that FNE, the action is blocked and this warning is shown:

```
Target TG unavailable on FNE
```

This validation is per system and applies to P25, DMR, NXDN, and analog resources. DMR checks the 24-bit RID/TGID and timeslot, and blocks non-clear algorithms while encrypted DMR is unavailable. NXDN checks the 16-bit RID/TGID, RAN, and required encryption key. Analog checks the 24-bit RID/TGID and optional voice-inversion code; it does not request an FNE encryption key.

Console also checks the encryption policy announced by that FNE for the target TG:

- **Encryption required:** clear TX is blocked with a warning.
- **Clear only:** encrypted TX is blocked with a warning.
- **Selectable:** either TX state is allowed, subject to normal mode and key validation.

This uses the resource's current encryption toggle, not merely whether a key is
configured. It applies to PTT, tones, and patch transmissions. Analog inversion
does not satisfy an encryption requirement, and encrypted DMR remains unsupported.
Older FNEs that do not announce these flags retain the previous behavior. The
FNE's own ACL enforcement remains authoritative.

---

# RX Activity

When selected resources receive traffic, the card shows RX activity and source information.

Tabs show an audio activity icon when a resource on that tab is receiving. Long tab names are trimmed so the activity icon remains visible.

---

# Receiving Pages

P25 pages addressed to the receiving system's configured Console RID play a local
alert three times and appear in **Event History**, even when no resources are selected.
The row shows the time, system name in the Channel column, and the sender's RID
and alias. Other fields stay blank. Its solid blue highlight clears after about
60 seconds; the entry remains in history. Pages arriving while the alert is
playing share that sound instead of overlapping or restarting it. Each page still
gets its own history row. Double-click any page in that batch to silence the shared
sound and clear that row's highlight; other rows keep their highlights. A page
received after playback ends starts a new alert, which older rows cannot silence.

This is automatic for each configured system. The alert is not transmitted or
recorded by TAR. Use **Radio > Page Subscriber** on another Console to send
a page to that system's Console RID.

Choose a specific system to send only through that FNE connection. **All Systems**
explicitly sends the page to the entered RID through every configured system,
using each system's own Console RID as the sender. Disconnected systems are
skipped and listed in a warning; pages are not queued for later delivery. Radio
check, inhibit, and uninhibit remain single-system commands.

Received pages are labeled with the system connection that delivered them, not
every system sharing the Console RID. Linked FNEs may forward a page onto more
than one connection, in which case each receiving system can show its own alert.
The debug log records the system and peer details for sent and received pages.

---

# Hidden Zone Tabs

Use **View > Tab Manager** to choose which codeplug zones appear across the top of the main console.

Hidden zones are removed from the main tab strip and collected behind a **More** tab. The **More** tab lists hidden zones using their configured tab colors. Click a hidden zone in **More** to show that zone again.

When a zone is hidden:

- channel cards in that zone are not created
- web stream chips in that zone are not created
- selected-channel and active-web-stream restore state for that zone is cleared
- patch and multi-select runtime activity ignores resources in that zone
- timed announcements targeting that zone are skipped while hidden

Saved layout, audio routing, TAR configuration, tone presets, and other per-resource settings are retained. If the zone is shown again, the resources come back using their saved settings.

---

# Web Stream Chips

Codeplug-defined web stream chips appear on the zone tab where they are configured.

Click a stream chip to start or stop playback. Streams load in the off state unless **Restore Selected Channels On Startup** is enabled and the stream was active at shutdown.

Stream chips use a compact volume slider. User volume changes are saved by stream name, and the chip turns green when audio is detected.

When a stream is starting, the chip turns amber while connecting. The console tries up to three connection attempts before marking the stream down. HTTP authentication or access rejections (401/403) stop immediately instead of retrying the same credentials.

If a stream URL is unreachable or cannot be decoded, the chip turns red and shows `Down`. Click a down stream once to return it to the off state.

Protected streams can use HTTP Basic Auth through `authUsername` and `authPassword` fields in the codeplug.

Web streams are local monitor widgets. They are not patch or multi-select members.

The reset tab layout action also moves web stream chips on the active tab and saves their new positions.

---

# Sticky Selected Channels

Controlled by:

```
Settings > Restore Selected Channels On Startup
```

When enabled:

- selected resources are restored on startup
- saved volume for restored resources is restored
- encrypted restored resources request keys after FNE connection and a short delay

When disabled:

- resources start unselected
- per-resource volumes start at default

---

# Card Indicator Icons

The top-right card indicator can show membership state.

Common meanings:

- active patch member
- disabled patch member
- multi-select member

Multi-select membership takes visual priority when both patch and multi-select memberships apply.

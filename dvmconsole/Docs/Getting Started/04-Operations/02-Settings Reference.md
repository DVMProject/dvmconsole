# Settings Reference

This page summarizes user-facing settings in the console.

---

# File Menu

## Codeplugs

- **Open Codeplug** (`Ctrl+O`): choose a file, or drop one `.yml` or `.yaml` file onto the main window.
- **Reload Codeplug** (`Ctrl+R`): read the current file again. Console reconnects and restores the current tab and active resources when they still exist.
- **Close Codeplug** (`Ctrl+W`): disconnect all systems and return to the startup view. The file and saved layout are kept, but Console will not reopen the codeplug on the next launch.

If a file fails validation, Console shows an error and keeps the current codeplug active.

## Import / Export Settings

Transfers saved user preferences, globally or for selected resources. Scoped imports leave unrelated resources and groups alone. Invalid or failed imports leave the existing settings unchanged.

Opens the Settings Transfer window.

Use this to move console preferences between machines without manually copying `UserSettings.json`.

The transfer file is a portable JSON file. You can choose which categories to export or import, including:

- console layout, widget positions, region frames, and hidden zone tabs
- audio routing and volumes
- TAR configuration
- patch and multi-select group state
- custom alert tones
- toolbar clocks
- startup restore state
- user preferences
- call history window preferences
- keybinds and selectable encryption state

Press `Ctrl+A` in the transfer window to select all categories and zone tabs.

To share only part of a console layout, enable **Limit transfer to selected zone tabs** and check the zones you want to include. Zone-scoped transfers only include resource/tab-scoped data, such as resource positions, per-resource volume/routing, TAR settings, selectable encryption state, selected resources, web streams, tone presets, timed announcements, and patch/multi-select memberships for those resources.

Global settings are intentionally skipped during a zone-scoped transfer so an imported file does not overwrite the other console's window size, global audio devices, clocks, keybinds, theme, startup behavior, or unrelated tabs.

During a zone-scoped import, a patch is left unchanged if some of its current members are not selected and the imported patch has a different one-way source or direction. Console lists the patches it skipped. To replace one, select the zones of all its current members and import again.

If channels in different zones share a talkgroup, a zone-scoped import only replaces the timed announcements and QCII/DTMF presets for the channels in the selected zones. If an imported alert tone has a different audio file from one also used outside those zones, it is added as a separate tone.

On import, only the selected categories are replaced. The console reloads the current codeplug/widgets after import so layout and routing changes take effect immediately.

---

# Settings Menu

## Audio Settings

Opens the Audio Settings window.

See **Audio Settings** for details.

## PTT Keybinds

Configures five single-key PTT bindings. Green follows the Ctrl + left-click primary resource; blue, amber, violet, and cyan target fixed resources. Use **Click to Edit** and then click a resource card to assign a fixed target. Multiple bindings can be held at once. See [Console Operation](01-Console%20Operation.md) for selection and release behavior.

## Console GPIO

Select the USB controller's COM port, then select a relay and check the triggers that should turn it on. Any checked trigger activates the relay. Clear all triggers to leave it unused, or select **Disabled** as the COM port to turn off automatic relay control. **Save** stores these settings in the current Console profile.

**Any TX** covers PTT, alerts, QCII, DTMF, and patch forwarding. **Transmit Error Popup** holds the relay while a transmit error dialog is open. **FNE Disconnected** stays on while any configured FNE is stopped or disconnected and clears when all are connected. **FNE Connection Change** pulses on each connect or disconnect.

**Test relay** pulses the selected relay on the selected port, including unused relays. If the port is already active, Console resumes its assigned outputs after the pulse. **Test relays 1-8 on Console startup** runs the sequence once when the controller first connects after launch.

The **Switch Inputs** tab configures six normally open switches on Arduino A0-A5
to GND, using Console GPIO v2 firmware. All inputs default to **Disabled**. Available
actions include momentary PTT bindings 1-5, acknowledge received pages, reconnect
one/all FNEs, send a P25 page to an explicit system/RID, mute local RX, and cancel
active outgoing tones. PTT never latches; reconnect interrupts calls. Local RX mute
does not affect TAR, patch forwarding, or alert sounds, and can be cleared from
the Radio menu. Input actions are suspended while this dialog is open.

One-shot actions require release and another press, with a five-second cooldown
per action shared across inputs. Holding a switch never repeats an action, and
presses during cooldown are ignored, not queued. PTT and momentary RX mute are exempt.

Release switches after startup, reconnect, or configuration changes before using
them. Disconnecting the controller releases its PTT requests without releasing
other PTT sources. Relay-only v1 firmware remains supported, without switch inputs.

**Optional hardware:** See [DVMConsole - GPIO Relay & Light Tower](https://makerworld.com/en/models/3862581-dvmconsole-gpio-relay-light-tower#profileId-4469149) on MakerWorld for the printable enclosure files, bill of materials (BOM), and PDF build guide. Use **Test relay** to check each light before assigning triggers.

## Clock Manager

Opens the Clock Manager window.

Clock Manager controls the optional clocks shown in the top-right toolbar area. Up to eight clocks can be enabled.

Each clock has:

- an enable/disable checkbox
- a UTC offset, such as `UTC+00`, `UTC-05`, or `UTC+09`
- a preset box color for visual grouping

Clock Manager also controls the shared clock display format:

- `Use 24-hour time`
- `Show seconds`

Clock settings are saved and restored on startup. Enabled clock slots, UTC offsets, colors, 12/24-hour mode, and seconds display are all sticky user preferences.

## Talkgroup Audio Recorder Configuration

Opens the TAR recording settings.

See **Configurations > Talkgroup Audio Recorder** for recording and retention details.

## Toggle Push To Talk Mode

When enabled, clicking PTT toggles transmit on or off.

When disabled, PTT behaves as press-and-hold.

Default:

```
Off
```

This setting is saved.

## Talk Permit Tone

When enabled, the console plays a short local tone when transmit begins.

This is local audio feedback only.

## Mute RX Audio While Transmitting

When enabled, local RX speaker playback is muted while the console is transmitting.

This does not block received network traffic, logs, patch forwarding, or RX visual state. It only suppresses local speaker playback during TX.

Use this when listening through speakers to reduce the chance of received audio feeding back into the microphone.

## Retain Patch State on Startup

When enabled, patch active/on-off state is restored on startup.

Patch members always persist. This setting only controls whether enabled patches come back enabled after restart.

Default:

```
Off
```

## Restore Selected Channels On Startup

When enabled, selected resources are restored on startup.

Restored selected encrypted resources request keys after the relevant FNE connection is established and a short delay has passed.

When disabled, selected resources and per-resource volume do not come back sticky on startup.

## Reset Settings

Clears saved user settings.

Use with care. This can remove saved window layout, widget positions, audio routing, selected channel state, and other preferences.

---

# View Menu

## Tab Manager

Opens the Tab Manager window.

Use this to choose which codeplug zones are shown in the main top tab strip.

Hidden zones are moved behind the **More** tab. Their resources and web stream chips stay off while hidden, but saved layout and per-resource configuration are kept so the zone can be shown again later.

At least one zone must remain visible.

## Select Widgets to Display

Controls whether major widget categories are shown.

## Lock Widgets

Prevents resource and status widgets from being moved and makes region frames click-through.

### Region Frames

Turn off **View > Lock Widgets**, right-click the tab background, and choose **Draw Region**. Drag a rectangle around the area to label, then enter a name and choose a color. Leave a little room above the cards for the label. Press **Esc** or right-click to cancel drawing.

Drag the label to move only the frame. Drag the bottom-right handle to resize it. Drawing, moving, and resizing snap to the same 5-unit grid as resource cards. Right-click the label to edit or delete the frame.

To move frames and cards together, left-drag from empty space across the frame labels and cards you want. Right-drag a highlighted card to move the selection as a block. The frame interior does not count toward selection, and cards inside a frame are not automatically included. Frames do not affect patching or transmission.

Frames are saved by tab name in **Console Layout** and are included when transferring selected zone tabs. Tabs with the same name in different codeplugs share their frames in the same profile.

## Fit Channel Display to Window Size

Resizes the channel display area to the current window.

## Reset Tab Layout

Snaps channel cards back to a grid-style layout.

## Snap Event History To Window

Keeps the Event History window aligned next to the main console when shown.

## Dark Mode

Toggles the app theme. Dark mode is the default for new settings; your saved theme preference is restored on startup.

## Select User Background

Chooses a custom background image for the main console.

## Always on Top

Keeps the console above other windows.

---

# Radio Menu

## Release All PTT

Press `Esc` in the main window or Groups to unkey all operator PTTs, including toggled, fixed, GPIO, patch and multi-select PTTs. This does not disable patch forwarding. Release any held PTT key or switch before pressing it again.

## Groups

Opens the Groups window.

---

# Tones Menu

## Manage Custom Alert Tones

Opens the Alert Tone Manager for custom WAV alert tones and timed announcements.

---

# Tools Menu

## FNE Connection Manager

Opens manual connection controls for configured FNE systems.

For systems configured with `syncRadioAliases: true`, **Sync Aliases** refreshes the FNE's RID alias list without restarting the connection. **RID Aliases** shows the sync status and alias count. Automatic refresh also runs after connecting; failures retain the previous list. See **Configurations > RID Aliases** for FNE and codeplug requirements.

## Talkgroup Audio Recorder Viewer

Opens saved TAR recordings.

See **Configurations > Talkgroup Audio Recorder** for playback and filtering details.

---

# Help Menu

## Debug Logs

Open **Help > Debug Logs** to view recent live Console and FNECore log output.

## Documentation

Opens this documentation viewer.

## About

Shows version and project information.

# Console GPIO

Console GPIO provides eight independently controlled relay outputs and six switch inputs over USB. The five-color tower light is the first DVMConsole use. A setup can use any subset of the outputs and inputs.

## Tower light

### Hardware

- [Arduino Uno R3](https://www.amazon.com/dp/B008GRTSV6)
- [ELEGOO eight-channel 5 V relay board](https://www.amazon.com/dp/B09ZQRLD95)
- [Five-color LED tower light](https://www.amazon.com/dp/B0FKG197YW), powered by a separate 12 V DC supply

The relay board includes 10 jumper wires for the Uno-to-relay connections. Connect the Uno to the Console PC with a USB data cable.

### Pin map

| Uno digital pin | Relay input | Tower light assignment |
| --- | --- | --- |
| D2 | IN1 | Red |
| D3 | IN2 | Amber |
| D4 | IN3 | Green |
| D5 | IN4 | Blue |
| D6 | IN5 | White |
| D7 | IN6 | Unassigned |
| D8 | IN7 | Unassigned |
| D9 | IN8 | Unassigned |

Keep D0 and D1 available for USB serial. The relay board uses active-low inputs. For a one-relay-at-a-time bench test, power the Uno over USB, connect its 5 V and GND pins to the relay board's VCC and GND, and leave the VCC/JD-VCC jumper installed. Use a separate regulated 5 V coil supply for the installed setup. [Uno R3 pinout](https://docs.arduino.cc/resources/pinouts/A000066-full-pinout.pdf) and [ELEGOO relay wiring guide](https://wiki.elegoo.com/en/oshw-parts-%26-accessories/8-CHANNEL).

Confirm the tower's common wire and current draw from its label or wiring diagram before wiring the 12 V supply and relay contacts. The color-to-event mapping will be configured in Console.

## Uno firmware

Open `ConsoleGpio.ino` in the Arduino IDE, select **Arduino Uno** and its COM port, and upload. To build the Arduino flash image from the repository root with Arduino CLI and the `arduino:avr` core installed, run:

```powershell
arduino-cli compile --fqbn arduino:avr:uno --output-dir .\artifacts\console-gpio\build .\firmware\ConsoleGpio
```

The application image is `artifacts/console-gpio/build/ConsoleGpio.ino.hex`. Use that file for a normal USB upload to an Uno with its bootloader installed.

### USB serial commands

Use 115200 baud, 8N1, and a newline after each command. The Uno can reset when the host opens the port. Wait for the bootloader to finish, then send `HELLO` to identify the firmware.

| Command | Reply | Behavior |
| --- | --- | --- |
| `HELLO` | `CONSOLE-GPIO 2 8 6` | Reports the protocol version, relay count, and switch input count. |
| `INPUTS` | `INPUTS HH` | Reads debounced switch states; bit 0 is A0 and bit 5 is A5. A set bit means pressed. Does not refresh the output watchdog. |
| `GET` | `STATE HH` | Reads the current output mask. |
| `SET 1 ON` | `STATE HH` | Energizes one relay. Channels are numbered 1 through 8. |
| `SET 1 OFF` | `STATE HH` | Releases one relay. |
| `MASK HH` | `STATE HH` | Replaces all eight output states in one command. `MASK 00` releases every relay. |
| `PING` | `STATE HH` | Refreshes the timeout while holding the current outputs. |

`HH` is a two-digit hexadecimal mask. Relay 1 is bit 0 and relay 8 is bit 7. For example, `MASK 81` requests relays 1 and 8. Invalid commands return `ERR` and preserve the current state.

Outputs start off and release after five seconds without a valid `SET`, `MASK`, or `PING`. A host should refresh the state about once a second while connected. For a bench test using Uno USB power, energize one relay at a time. A `STATE` reply confirms the commanded output state. Check the relay LED or contacts to confirm hardware operation.

The earlier relay-only firmware was bench-tested on an Uno R3. The v2 switch-input firmware requires a separate upload and physical switch test; simulated input checks do not establish wiring or contact operation. Current Console also accepts v1 firmware for relay-only operation. Older Console builds expecting v1 do not accept the v2 handshake, so update Console before uploading v2.

## Switch inputs

Connect each normally open, dry-contact switch between **A0-A5 and Arduino GND**.
These analog-header pins are used as digital inputs with internal pull-ups and
30 ms debounce. Do not supply voltage from the tower light or relay coils to
these pins. A4/A5 must not also be used for I2C accessories in this setup.

Under **Settings > Console GPIO > Switch Inputs**, all six inputs start disabled.
Assign PTT binding 1-5, page acknowledgement, one/all-system reconnect, a P25
page with an explicit system/RID, local RX mute, or cancellation of active
outgoing tones. PTT is momentary only: press to transmit and release to stop,
regardless of keyboard toggle mode. PTT 1 requires a green Ctrl + left-click
resource selection; without one it does nothing, never keys all resources.
Reconnect interrupts active calls. A digital
page already sent cannot be recalled; tone cancellation stops active generated
audio, not future announcements.

The input display works while settings are open, but actions are suspended.
One-shot actions have a five-second cooldown per action shared across inputs.
Release and press again after cooldown; holding never repeats and early presses
are discarded, not queued. PTT and momentary RX mute are exempt.
After startup, reconnect, settings changes, or resource reload, release a held
switch before pressing it again. Losing the controller releases its PTT and
momentary mute requests; other PTT sources retain their own requests. Local RX
mute does not affect TAR, patch forwarding, or page alerts. The Settings menu
offers an unmute command while GPIO has muted live playback.

## Console settings

Open **Settings > Console GPIO**, select the controller's COM port, and select a relay to edit its triggers under **Transmit**, **Receive**, and **System**. Any checked trigger activates that relay. Clear all triggers to leave it unused. **Refresh** updates the port list after plugging in the Uno. **Save** stores the selected triggers, port, and startup test preference in the current Console profile.

Use **Test relay** to pulse the selected output for 350 ms. Automatic outputs on that controller resume after the test. With **Test relays 1-8 on Console startup** enabled, Console pulses all eight relays in order on the first successful connection after launch. Both tests pulse one relay at a time.

| Trigger | Behavior |
| --- | --- |
| Any TX | On during an outbound channel stream, including PTT, generated tones, and patch forwarding. |
| Secure TX | On during an outbound channel stream using digital encryption. |
| PTT TX | On during operator PTT, including multi-select and patch-group PTT. |
| Alert Tone TX | On during built-in, custom, and hold tone transmission. |
| QCII TX | On during transmission of a QCII preset. |
| DTMF TX | On during transmission of a DTMF preset. |
| Any RX | On while a live call is being received. |
| Secure RX | On while a live encrypted call is being received. |
| Page Received | On while Event History has an unacknowledged incoming page. |
| Transmit Error Popup | On while a transmit error or warning popup is open. |
| PTT Denied Without Popup | One-second pulse when PTT is blocked without a popup. |
| FNE Disconnected | On while any configured FNE is stopped or disconnected. Clears when all are connected. |
| FNE Connection Change | One-second pulse on an FNE connect or disconnect. |

For a single fault light, check both **Transmit Error Popup** and **PTT Denied Without Popup** on that relay. Add **FNE Connection Change** to the same relay only if it should also pulse for connection transitions. Profiles with the earlier Warning assignment load with the first two triggers checked.

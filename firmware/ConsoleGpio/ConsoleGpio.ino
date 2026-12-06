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
*/

#include <Arduino.h>
#include <string.h>

constexpr uint8_t firstRelayPin = 2;
constexpr uint8_t relayCount = 8;
constexpr uint8_t inputCount = 6;
constexpr unsigned long inputDebounceMs = 30;
constexpr unsigned long outputTimeoutMs = 5000;

uint8_t inputMask = 0;
uint8_t rawInputMask = 0;
unsigned long inputChangedAt[inputCount] = {};

/** Debounces normally open switches from A0-A5 to GND without blocking outputs. */
void updateInputs()
{
    const unsigned long now = millis();
    for (uint8_t input = 0; input < inputCount; ++input)
    {
        const uint8_t bit = 1U << input;
        const bool pressed = digitalRead(A0 + input) == LOW;
        if (pressed != ((rawInputMask & bit) != 0))
        {
            rawInputMask ^= bit;
            inputChangedAt[input] = now;
        }
        if (now - inputChangedAt[input] >= inputDebounceMs)
            inputMask = (inputMask & ~bit) | (rawInputMask & bit);
    }
}

uint8_t relayMask = 0;
unsigned long lastOutputCommandMs = 0;
char command[12];
uint8_t commandLength = 0;
bool discardCommand = false;

/** Applies a mask with relay 1 in the least significant bit. */
void applyRelayMask(uint8_t mask)
{
    if (mask == relayMask)
        return;

    for (uint8_t relay = 0; relay < relayCount; ++relay)
    {
        const uint8_t bit = 1U << relay;
        if ((mask ^ relayMask) & bit)
            digitalWrite(firstRelayPin + relay, (mask & bit) ? LOW : HIGH);
    }

    relayMask = mask;
}

/** Replies with the commanded output state as two hexadecimal digits. */
void reportRelayMask()
{
    Serial.print(F("STATE "));
    if (relayMask < 0x10)
        Serial.print('0');
    Serial.println(relayMask, HEX);
}

int decodeHexDigit(char digit)
{
    if (digit >= '0' && digit <= '9')
        return digit - '0';
    if (digit >= 'A' && digit <= 'F')
        return digit - 'A' + 10;
    if (digit >= 'a' && digit <= 'f')
        return digit - 'a' + 10;
    return -1;
}

void setRelayMask(uint8_t mask)
{
    applyRelayMask(mask);
    lastOutputCommandMs = millis();
    reportRelayMask();
}

void handleCommand()
{
    if (strcmp(command, "HELLO") == 0)
    {
        Serial.println(F("CONSOLE-GPIO 2 8 6"));
        return;
    }

    if (strcmp(command, "INPUTS") == 0)
    {
        Serial.print(F("INPUTS "));
        if (inputMask < 0x10)
            Serial.print('0');
        Serial.println(inputMask, HEX);
        return;
    }

    if (strcmp(command, "GET") == 0)
    {
        reportRelayMask();
        return;
    }

    if (strcmp(command, "PING") == 0)
    {
        lastOutputCommandMs = millis();
        reportRelayMask();
        return;
    }

    if (commandLength == 7 && strncmp(command, "MASK ", 5) == 0)
    {
        const int high = decodeHexDigit(command[5]);
        const int low = decodeHexDigit(command[6]);
        if (high >= 0 && low >= 0)
        {
            setRelayMask(static_cast<uint8_t>((high << 4) | low));
            return;
        }
    }

    if (commandLength >= 8 && strncmp(command, "SET ", 4) == 0 &&
        command[4] >= '1' && command[4] <= '8' && command[5] == ' ')
    {
        const uint8_t bit = 1U << (command[4] - '1');
        if (strcmp(command + 6, "ON") == 0)
        {
            setRelayMask(relayMask | bit);
            return;
        }
        if (strcmp(command + 6, "OFF") == 0)
        {
            setRelayMask(relayMask & ~bit);
            return;
        }
    }

    Serial.println(F("ERR"));
}

void setup()
{
    for (uint8_t relay = 0; relay < relayCount; ++relay)
    {
        const uint8_t pin = firstRelayPin + relay;
        // Set the latch before enabling drive on each active-low input.
        digitalWrite(pin, HIGH);
        pinMode(pin, OUTPUT);
    }

    for (uint8_t input = 0; input < inputCount; ++input)
    {
        pinMode(A0 + input, INPUT_PULLUP);
        if (digitalRead(A0 + input) == LOW)
            inputMask |= 1U << input;
    }
    rawInputMask = inputMask;
    Serial.begin(115200);
}

void loop()
{
    updateInputs();
    // A vanished host must not leave an output energized.
    if (relayMask != 0 && millis() - lastOutputCommandMs >= outputTimeoutMs)
        applyRelayMask(0);

    const int nextByte = Serial.read();
    if (nextByte < 0)
        return;

    if (nextByte == '\n')
    {
        if (discardCommand)
            Serial.println(F("ERR"));
        else
        {
            // Accept the optional carriage return from serial terminals.
            if (commandLength > 0 && command[commandLength - 1] == '\r')
                --commandLength;
            if (commandLength > 0)
            {
                command[commandLength] = '\0';
                handleCommand();
            }
        }

        commandLength = 0;
        discardCommand = false;
    }
    else if (!discardCommand)
    {
        if (commandLength == sizeof(command) - 1 ||
            (nextByte < ' ' && nextByte != '\r') || nextByte > '~')
            discardCommand = true;
        else
            command[commandLength++] = static_cast<char>(nextByte);
    }
}

// Appended to the SDK's GameCube input backend. Keep the SI buffers alive
// until the interrupt callback publishes a complete three-key snapshot.
#include <ogc/si.h>
static u32 keyboard_command = 0x54000000;
static u32 keyboard_reply[4][2];
static volatile u32 keyboard_state[4];

static void keyboard_complete(s32 channel, u32 error)
{
    if (error) {
        if (error & SI_ERROR_NO_RESPONSE) keyboard_state[channel] = 0;
        return;
    }
    u32 counter = keyboard_reply[channel][0] >> 24;
    u32 keys = keyboard_reply[channel][1];
    if (((counter ^ keys ^ (keys >> 8) ^ (keys >> 16) ^ (keys >> 24)) & 255) == 0)
        keyboard_state[channel] = 0x1000000 | (keys >> 8);
}

// Type checks can complete immediately or on the SI interrupt. Decode the
// raw type only after libogc has finished probing, including on hotplug.
static void keyboard_type(s32 channel, u32 raw)
{
    u32 type = SI_DecodeType(raw);
    if (type == SI_ERROR_BUSY) return;
    if (type != SI_GC_KEYBOARD) {
        keyboard_state[channel] = 0;
        return;
    }
    SI_Transfer(channel, &keyboard_command, 3, keyboard_reply[channel], 8, keyboard_complete, 0);
}

int animaltown_keyboard(int channel)
{
    if (channel < 1 || channel > 3) return 0;
    if (!SI_IsChanBusy(channel)) SI_GetTypeAsync(channel, keyboard_type);
    return keyboard_state[channel];
}

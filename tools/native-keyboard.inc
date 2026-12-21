// Appended to the SDK's GameCube input backend. libogc schedules each new
// transfer relative to the preceding completion, independently of rendering.
#include <ogc/si.h>
enum { KEYBOARD_REPORTS = 16, KEYBOARD_MORE = 1 << 25 };
static u32 keyboard_command = 0x54000000;
static u32 keyboard_reply[4][2];
typedef struct {
    u32 latest, reports[KEYBOARD_REPORTS];
    unsigned first, count, remaining;
} KeyboardPort;
static volatile KeyboardPort keyboard_ports[4];

static void keyboard_disconnect(s32 channel)
{
    volatile KeyboardPort *port = &keyboard_ports[channel];
    port->latest = port->count = port->remaining = 0;
}

static void keyboard_complete(s32 channel, u32 error)
{
    volatile KeyboardPort *port = &keyboard_ports[channel];
    if (error) {
        if (error & SI_ERROR_NO_RESPONSE) keyboard_disconnect(channel);
        return;
    }
    u32 counter = keyboard_reply[channel][0] >> 24;
    u32 keys = keyboard_reply[channel][1];
    if ((counter ^ keys ^ (keys >> 8) ^ (keys >> 16) ^ (keys >> 24)) & 255) return;

    // Retain releases too, including a release and repeat between two frames.
    u32 report = 0x1000000 | (keys >> 8);
    if (report != port->latest) {
        port->latest = report;
        if (port->count == KEYBOARD_REPORTS) {
            port->first = (port->first + 1) % KEYBOARD_REPORTS;
            port->count--;
        }
        port->reports[(port->first + port->count) % KEYBOARD_REPORTS] = report;
        port->count++;
    }
    // Stop after about half a second if the game stops consuming input.
    if (port->remaining) {
        port->remaining--;
        SI_Transfer(channel, &keyboard_command, 3, keyboard_reply[channel], 8, keyboard_complete, 8000);
    }
}

static void keyboard_type(s32 channel, u32 raw)
{
    u32 type = SI_DecodeType(raw);
    if (type == SI_ERROR_BUSY) return;
    if (type != SI_GC_KEYBOARD) {
        keyboard_disconnect(channel);
        return;
    }
    SI_Transfer(channel, &keyboard_command, 3, keyboard_reply[channel], 8, keyboard_complete, 0);
}

int animaltown_keyboard(int channel)
{
    if (channel < 1 || channel > 3) return 0;
    volatile KeyboardPort *port = &keyboard_ports[channel];
    u32 level;
    _CPU_ISR_Disable(level);
    port->remaining = 64;
    if (!SI_IsChanBusy(channel)) SI_GetTypeAsync(channel, keyboard_type);
    u32 report = port->latest;
    if (port->count) {
        report = port->reports[port->first];
        port->first = (port->first + 1) % KEYBOARD_REPORTS;
        if (--port->count) report |= KEYBOARD_MORE;
    }
    _CPU_ISR_Restore(level);
    return (int)report;
}

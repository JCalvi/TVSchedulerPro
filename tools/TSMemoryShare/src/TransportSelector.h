#pragma once
#include <cstring>

// One selector per recording, downstream of the shared tuner ring. Never
// concatenate PSI section samples with TS packets or edit the shared data.
class TransportSelector {
    static constexpr int packet = 188;
    bool selected[8192] = {};
    bool enabled = false;
    bool locked = false;
    unsigned char pending[packet * 2] = {};
    int held = 0;

    static bool header(const unsigned char* p) {
        return p[0] == 0x47 && (p[3] & 0x30) != 0;
    }
public:
    static constexpr int block = packet * 16;

    bool configure(const unsigned long* pids, int count) {
        if (!pids || count < 1 || count > 256 || pids[0] != 0) return false;
        for (int i = 0; i < count; ++i)
            if (pids[i] >= 8191 || (i && pids[i] <= pids[i-1])) return false;
        std::memset(selected, 0, sizeof selected);
        for (int i = 0; i < count; ++i) selected[pids[i]] = true;
        enabled = true;
        reset();
        return true;
    }

    void reset() { held = 0; locked = false; }

    // Exactly one ring block in, at most one block out. On a reader joining
    // mid-packet, retain two sync intervals to confirm the phase next time.
    int filter(unsigned char* data, bool& lost) {
        if (!enabled) return block;
        unsigned char bytes[block + sizeof pending];
        std::memcpy(bytes, pending, held);
        std::memcpy(bytes + held, data, block);
        const int size = held + block;
        int pos = 0, written = 0;
        while (pos + packet <= size) {
            const auto* p = bytes + pos;
            if (locked && !header(p)) {
                locked = false;
                lost = true;
            }
            if (!locked) {
                if (size - pos <= 2 * packet) break;
                if (!header(p) || p[packet] != 0x47 || p[2 * packet] != 0x47) {
                    ++pos;
                    continue;
                }
                locked = true;
            }
            const int pid = ((p[1] & 31) << 8) | p[2];
            if (selected[pid]) {
                if (written == block) break;
                std::memcpy(data + written, p, packet);
                written += packet;
            }
            pos += packet;
        }
        held = size - pos;
        std::memcpy(pending, bytes + pos, held);
        return written;
    }
};

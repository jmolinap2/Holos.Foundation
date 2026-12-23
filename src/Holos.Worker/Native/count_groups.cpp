#include <algorithm>
#include <cstdint>

// El llamador presta cinco enteros por fila y conserva la propiedad del búfer.
// No se reciben cadenas, identificadores de inquilinos ni punteros persistentes.
extern "C" int count_groups_v1(std::int32_t* buffer, int capacity, int n) noexcept {
    if (!buffer || n <= 0 || n > capacity / 5) return 0;
    const auto* hashes = buffer;
    auto* first = buffer + n;
    auto* counts = first + n;
    auto* slots = counts + n;
    const auto size = static_cast<unsigned>(2 * n);
    std::fill_n(slots, size, -1);
    for (int i = 0; i < n; ++i) {
        if (first[i] < 0) continue;
        auto slot = static_cast<unsigned>(hashes[i]) % size;
        unsigned probes = 0;
        while (slots[slot] >= 0 && hashes[slots[slot]] != hashes[i]) {
            if (++probes > 64) return 0;
            if (++slot == size) slot = 0;
        }
        if (slots[slot] < 0) {
            slots[slot] = i;
            counts[i] = 0;
        }
        first[i] = slots[slot];
        ++counts[first[i]];
    }
    return 1;
}

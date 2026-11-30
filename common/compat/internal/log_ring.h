/* SPDX-License-Identifier: Apache-2.0 */
/* The parts of the RAM log (log_ram.c) that need no lock and no clock: the
 * retained ring buffer, the time stamp and line prefix, and the rate-limit
 * decision.  The caller holds the lock.  Kept apart so the host tests
 * (common/tests/log_ring.c) can run them.  All four builds keep their log
 * in this ring (the Zephyr build through its log backend,
 * common/compat/port/zephyr/log_ram_backend.c); the prefix is that of
 * Zephyr's log_output.c, with the time stamp of log_ring_timestamp(), which
 * the Zephyr build's backend gives Zephyr's log_output as its custom time
 * stamp.
 */

#ifndef COMMON_COMPAT_INTERNAL_LOG_RING_H
#define COMMON_COMPAT_INTERNAL_LOG_RING_H

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

/* LOG_RAM_SIZE, the ring's size in bytes, is the OS's (its app_log_os.h:
 * 8192 in the NuttX build, whose fatal error report with the task list has
 * to fit from its first line; 4096 in the Zephyr, FreeRTOS and ThreadX
 * builds).
 */

#include "app_log_os.h"

#ifndef LOG_RAM_SIZE
#  error "app_log_os.h must define LOG_RAM_SIZE"
#endif

/* 0x4c4f4752 ("LOGR") with the size mixed in (0x4c4f6752 for 8192,
 * 0x4c4f5752 for 4096), so that a ring of another size left in RAM by
 * another OS's firmware (the NuttX build's against the others') fails the
 * header check at boot and is emptied instead of being read with the wrong
 * wrap-around.  Rings of the same size have the same header; whether one
 * is read after flashing another OS's firmware depends only on whether the
 * two linker scripts put it at the same address.
 */

#define LOG_RAM_MAGIC (0x4c4f4752U ^ LOG_RAM_SIZE)

/* Kept across a reset in .noinit (Zephyr: __noinit). */

struct retained_log
{
  uint32_t magic;
  uint32_t magic_inverse;
  size_t start;
  size_t length;
  char buffer[LOG_RAM_SIZE];
};

/* Empty the ring unless its header is intact (magic, its inverse, start and
 * length in range).
 */

void log_ring_validate(struct retained_log *log);

/* Append bytes, pushing the oldest ones out when full (the result of a
 * byte-by-byte loop, with at most two copies); *dropped counts the bytes
 * pushed out since boot.
 */

void log_ring_store(struct retained_log *log, uint64_t *dropped,
                    const char *data, size_t length);

/* One piece for "dmesg" (common/shell/dmesg/dmesg_shell.c, common/shell/dmesg/port/nuttx):
 * *position numbers bytes from boot like dropped.  On the first call
 * (*first) or when the bytes at *position have been pushed out, start from
 * the oldest byte.  Copies up to max bytes from *position into piece and
 * returns how many; the caller adds that to *position.
 */

size_t log_ring_piece(const struct retained_log *log, uint64_t dropped,
                      uint64_t *position, bool *first, char *piece,
                      size_t max);

/* The time stamp of a line, "[HH:MM:SS.uuuuuu] ": us is microseconds;
 * hours are printed with at least two digits, then six digits of
 * microseconds.  Writes it with a terminating NUL into buf, which has room
 * for LOG_RING_TIMESTAMP_SIZE bytes, and returns its length.  Zephyr's own
 * format has a comma between milliseconds and microseconds
 * ("[HH:MM:SS.mmm,uuu] "); the Zephyr build uses this one instead
 * (CONFIG_LOG_OUTPUT_FORMAT_CUSTOM_TIMESTAMP).
 */

#define LOG_RING_TIMESTAMP_SIZE 40

int log_ring_timestamp(char *buf, uint64_t us);

/* The line prefix of Zephyr's log_output.c with LOG_OUTPUT_FLAG_TIMESTAMP |
 * FORMAT_TIMESTAMP | LEVEL, 64-bit timestamps and the time stamp of
 * log_ring_timestamp(): "[HH:MM:SS.uuuuuu] <lvl> module: ", or
 * "module.func: " when func is not NULL.  Returns the length (snprintf
 * rules).
 */

int log_ring_prefix(char *buf, size_t size, uint64_t us, int level,
                    const char *module, const char *func);

/* The rate-limit decision of Zephyr's _LOG_RATELIMIT_CORE for a call site
 * whose state is *last_ms and *skipped, at uptime now_ms (32-bit
 * milliseconds).  The caller makes it atomic.
 */

bool log_ring_ratelimit(uint32_t *last_ms, uint32_t *skipped,
                        uint32_t now_ms, uint32_t rate_ms,
                        uint32_t *skipped_out);

#endif /* COMMON_COMPAT_INTERNAL_LOG_RING_H */

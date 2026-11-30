/* SPDX-License-Identifier: Apache-2.0 */
#ifndef COMMON_SERVICES_TIME_SYNC_INCLUDE_TIME_SYNC_H
#define COMMON_SERVICES_TIME_SYNC_INCLUDE_TIME_SYNC_H

#include <stdbool.h>
#include <stdint.h>

void time_sync_init(void);
/* True while the server time estimate is recent. */
bool time_sync_is_ready(void);
/* The board clock that the estimate refers to: microseconds since boot,
 * never stepped. */
int64_t time_sync_mono_us(void);
/* Server (Unix) time in microseconds for a board time. The result is
 * continuous and strictly increasing with mono_us: corrections are spread
 * over seconds, except for the first one and steps of half a second or more.
 * *delay_us is the round trip of the exchange the estimate rests on.
 * Returns false while no recent estimate exists or for a time before the
 * last correction. */
bool time_sync_unix_us(int64_t mono_us, int64_t *unix_us, uint32_t *delay_us);
/* The unsmoothed estimate for the same instant. It is the better value at
 * any one moment but jumps by a few milliseconds, in either direction, when
 * the underlying exchange changes; do not use it to order events. */
bool time_sync_estimate_us(int64_t mono_us, int64_t *unix_us, uint32_t *delay_us);

/* Room for the server's IPv4 address as text, with its NUL (INET_ADDRSTRLEN). */
#define TIME_SYNC_SERVER_LEN 16

/* The state of the synchronization at one moment (time_sync_status_get()). */
struct time_sync_status {
	/* The server of the last resolution ("a.b.c.d"); empty before the
	 * first one. */
	char server[TIME_SYNC_SERVER_LEN];
	/* The estimate is recent: unix_us, smoothed_us and delay_us hold. */
	bool ready;
	int64_t unix_us;     /* the estimate now (time_sync_estimate_us()) */
	int64_t smoothed_us; /* the smoothed time now (time_sync_unix_us()) */
	uint32_t delay_us;   /* round trip of the exchange in use */
	/* Milliseconds of uptime since the last accepted reply. */
	int64_t last_reply_age_ms;
	/* Counters since boot, and the result of the last exchange (0 or a
	 * negative errno). */
	int queries, timeouts, rejected, last_error, clock_steps;
	/* The estimate since the last connection: the replies it took, the
	 * round trips (last and shortest), the rate between the clocks and
	 * the newest reply's distance from the estimate before it. */
	uint32_t replies, last_delay_us, min_delay_us;
	bool rate_valid;
	int64_t rate_ppb, last_residual_us;
	/* The smoothed time: its current correction rate and the corrections
	 * applied at once. */
	int64_t slew_ppb;
	uint32_t steps;
};

/* Fills *status, taken under the synchronization's lock. */
void time_sync_status_get(struct time_sync_status *status);

#endif

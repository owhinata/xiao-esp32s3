/* SPDX-License-Identifier: Apache-2.0 */
/* The "ntp" command: "ntp status" shows the time synchronization
 * (common/services/time_sync, time_sync.h) from one snapshot of its state
 * (time_sync_status_get()) and the server options (CONFIG_NINA_NTP_*).
 */
#include <inttypes.h>
#include <zephyr/kernel.h>
#include <zephyr/shell/shell.h>
#include "time_sync.h"

#define ITEM(sh, name, format, ...) shell_print(sh, "  %-27s " format, name ":", __VA_ARGS__)

static int cmd_ntp_status(const struct shell *sh, size_t argc, char **argv)
{
	struct time_sync_status st;

	ARG_UNUSED(argc);
	ARG_UNUSED(argv);
	time_sync_status_get(&st);
	shell_print(sh, "state: %s", st.ready ? "synchronized" : "not synchronized");
	ITEM(sh, "server", "%s:%u%s", st.server[0] ? st.server : "none", CONFIG_NINA_NTP_PORT,
	     sizeof(CONFIG_NINA_NTP_SERVER) == 1 ? " (default gateway)"
						 : " (" CONFIG_NINA_NTP_SERVER ")");
	ITEM(sh, "interval_ms", "%d", CONFIG_NINA_NTP_INTERVAL_MS);
	if (st.ready) {
		ITEM(sh, "unix_time", "%" PRId64 ".%06" PRId64, st.smoothed_us / USEC_PER_SEC,
		     st.smoothed_us % USEC_PER_SEC);
		ITEM(sh, "last_reply_ms_ago", "%" PRId64, st.last_reply_age_ms);
	}
	shell_print(sh, "exchanges:");
	ITEM(sh, "queries", "%d", st.queries);
	ITEM(sh, "replies", "%" PRIu32, st.replies);
	ITEM(sh, "timeouts", "%d", st.timeouts);
	ITEM(sh, "rejected", "%d", st.rejected);
	ITEM(sh, "last_error", "%d", st.last_error);
	if (!st.replies) {
		return 0;
	}
	/* Round trip without the server's processing time. Half of the one in
	 * use bounds the error from an asymmetric path. */
	shell_print(sh, "round_trip:");
	ITEM(sh, "last_us", "%" PRIu32, st.last_delay_us);
	ITEM(sh, "min_us", "%" PRIu32, st.min_delay_us);
	if (st.ready) {
		ITEM(sh, "in_use_us", "%" PRIu32, st.delay_us);
	}
	shell_print(sh, "clock:");
	ITEM(sh, "rate_valid", "%d", st.rate_valid);
	ITEM(sh, "rate_ppb", "%" PRId64, st.rate_ppb);
	ITEM(sh, "last_residual_us", "%" PRId64, st.last_residual_us);
	ITEM(sh, "slew_ppb", "%" PRId64, st.slew_ppb);
	if (st.ready) {
		ITEM(sh, "smoothed_minus_estimate_us", "%" PRId64, st.smoothed_us - st.unix_us);
	}
	ITEM(sh, "steps", "%" PRIu32, st.steps);
	ITEM(sh, "realtime_clock_steps", "%d", st.clock_steps);
	return 0;
}

SHELL_STATIC_SUBCMD_SET_CREATE(ntp_commands,
			       SHELL_CMD(status, NULL,
					 "Show time synchronization status",
					 cmd_ntp_status),
			       SHELL_SUBCMD_SET_END);
SHELL_CMD_REGISTER(ntp, &ntp_commands, "Network time synchronization", NULL);

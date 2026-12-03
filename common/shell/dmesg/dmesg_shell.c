/* SPDX-License-Identifier: MIT */
/* The "dmesg" shell command on the RAM log (common/compat/include/log_ram.h),
 * for the builds that run the Zephyr shell's commands: the Zephyr build
 * (port/zephyr/dmesg_shell.cmake here) and the builds on the compatibility
 * layer's shell (port/pico_sdk/dmesg_shell.cmake); NuttX has its own
 * application with the same text, port/nuttx/dmesg_main.c.  The
 * log in pieces of up to 96 bytes, so that no second copy of it is needed; the
 * position counts bytes from the start (log_ram_piece()), which keeps it
 * valid when new messages push old ones out while printing; printing stops
 * at the end the log had when the command started (log_ram_end()), so what
 * is logged meanwhile waits for the next "dmesg".  Arguments are ignored.
 */

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#include <zephyr/shell/shell.h>

#include "log_ram.h"

static int cmd_dmesg(const struct shell *sh, size_t argc, char **argv)
{
	char piece[97];
	uint64_t position = 0;
	uint64_t end = log_ram_end();
	bool first = true;
	bool any = false;

	(void)argc;
	(void)argv;
	for (;;) {
		size_t n = log_ram_piece(&position, &first, piece, sizeof(piece) - 1);

		if (n == 0 || position >= end) {
			break;
		}
		if (n > end - position) {
			n = (size_t)(end - position);
		}
		piece[n] = '\0';
		shell_fprintf(sh, SHELL_NORMAL, "%s", piece);
		position += n;
		any = true;
	}
	if (!any) {
		shell_print(sh, "No logs.");
	}
	return 0;
}

SHELL_CMD_REGISTER(dmesg, NULL, "Show logs stored in RAM", cmd_dmesg);

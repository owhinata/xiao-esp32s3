/* SPDX-License-Identifier: MIT */
/* The commands of the shell engine and their execution.
 *
 * Commands are written as in Zephyr: a handler
 *
 *   int handler(const struct shell *sh, size_t argc, char **argv)
 *
 * registered with SHELL_CMD_REGISTER() or SHELL_CMD_ARG_REGISTER() of
 * <zephyr/shell/shell.h>, with its subcommand sets, in the shared sources
 * (common/) and in the build's.  The build defines
 * Z_SHELL_CMD_ROOT_GLOBAL for every source, so a registration makes the
 * global root entry z_shell_root_<syntax>; the application lists the roots
 * in its table, shell_engine_cmds[] (sorted by name, as Zephyr sorts its
 * root commands), with SHELL_ENGINE_CMD(syntax).  A command written for
 * NuttX's builtin applications on common/compat/include/subcmd.h (an
 * int main(int argc, char **argv) that calls subcmd_main()) is listed with
 * SHELL_ENGINE_MAIN(name, help, function).
 *
 * shell_engine_execute() runs one line in the calling task (a session's
 * task, bound to its console): the words are split as Zephyr's shell splits
 * them (shell_argv.h), the first one names the command, and the root's
 * words are matched, checked and run by common/compat/shell_cmd/zshell.c
 * with Zephyr's help, wildcards and argument count check.  Its output goes
 * to the session (shell_console.h).
 */

#ifndef COMMON_COMPAT_INCLUDE_SHELL_ENGINE_H
#define COMMON_COMPAT_INCLUDE_SHELL_ENGINE_H

#include <stddef.h>

#include <zephyr/shell/shell.h>

struct shell_engine_cmd {
	const struct shell_static_entry *root; /* or NULL for main */
	const char *name;                      /* main's */
	const char *help;                      /* main's */
	int (*main)(int argc, char **argv);
};

#define SHELL_ENGINE_CMD(syntax)                                                                   \
	{                                                                                          \
		.root = &z_shell_root_##syntax,                                                    \
	}

#define SHELL_ENGINE_MAIN(_name, _help, _main)                                                     \
	{                                                                                          \
		.name = (_name), .help = (_help), .main = (_main),                                 \
	}

/* Declares the root of a command registered in another source. */
#define SHELL_ENGINE_CMD_DECLARE(syntax)                                                           \
	extern const struct shell_static_entry z_shell_root_##syntax

/* The application's table. */
extern const struct shell_engine_cmd shell_engine_cmds[];
extern const size_t shell_engine_cmd_count;

/* Words of a command line, with the command (Zephyr: CONFIG_SHELL_ARGC_MAX
 * 30); one more is split off so that zshell.c sees a longer line and
 * reports "Too many arguments in the command."
 */
#define SHELL_ENGINE_ARGC_MAX 30

/* Runs LINE (changed in place) in the calling task.  Returns the
 * command's exit status (0 when its handler returned 0, else 1), 0 for an
 * empty line, 1 for a quote that is not closed and a name that is no
 * command (Zephyr's messages, on stderr).
 */
int shell_engine_execute(char *line);

/* Tab completion of the commands, for the line editor's source
 * (cli.h, struct cli_completion), as Zephyr's shell completes: the root
 * commands for the first word, else the subcommands (static or dynamic) of
 * the deepest command that the words before the last name (words with '*'
 * or '?' are passed over); the word completed is the one after that command
 * (the last, unless a word before it names nothing).  begin() splits the
 * LEN characters of LINE before the cursor as shell_engine_execute() does
 * and returns the state (on the heap), or NULL when the first word names no
 * command; *WORD is the word completed, or NULL.  get() gives the
 * IDX-th name (NULL after the last), end() frees the state.  From the
 * session's task.
 */
void *shell_engine_complete_begin(const char *line, size_t len, const char **word);
const char *shell_engine_complete_get(void *state, size_t idx);
void shell_engine_complete_end(void *state);

/* The help of the table (Zephyr's "Available commands:" list).  The
 * engine registers the command "help", which prints it; the application
 * lists it in its table as SHELL_ENGINE_CMD(help).
 */
void shell_engine_help(void);

#endif /* COMMON_COMPAT_INCLUDE_SHELL_ENGINE_H */

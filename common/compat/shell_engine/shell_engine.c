/* SPDX-License-Identifier: MIT */
/* The commands of the shell engine, their execution and their completion
 * (shell_engine.h).
 */

#include <ctype.h>
#include <stdbool.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include <zephyr/shell/shell.h>
#include <zephyr/sys/sys_getopt.h>

#include "shell_engine.h"
#include "shell_argv.h"
#include "subcmd.h"

/* Zephyr's SHELL_MSG_CMD_NOT_FOUND. */
#define MSG_CMD_NOT_FOUND ": command not found"

static const char *cmd_name(const struct shell_engine_cmd *cmd)
{
	return cmd->root != NULL ? cmd->root->syntax : cmd->name;
}

static const char *cmd_help_text(const struct shell_engine_cmd *cmd)
{
	const char *help = cmd->root != NULL ? cmd->root->help : cmd->help;

	if (shell_help_is_structured(help)) {
		return ((const struct shell_cmd_help *)help)->description;
	}
	return help;
}

static const struct shell_engine_cmd *find(const char *name)
{
	for (size_t i = 0; i < shell_engine_cmd_count; i++) {
		if (strcmp(cmd_name(&shell_engine_cmds[i]), name) == 0) {
			return &shell_engine_cmds[i];
		}
	}
	return NULL;
}

/* z_shell_help_subcmd_print() for the root commands, with
 * help_item_print()'s layout (common/compat/shell_cmd/zshell.c).
 */
void shell_engine_help(void)
{
	size_t longest = 0;

	for (size_t i = 0; i < shell_engine_cmd_count; i++) {
		size_t n = strlen(cmd_name(&shell_engine_cmds[i]));

		longest = n > longest ? n : longest;
	}
	printf("Available commands:\n");
	for (size_t i = 0; i < shell_engine_cmd_count; i++) {
		const char *help = cmd_help_text(&shell_engine_cmds[i]);

		printf("  %-*s", (int)longest, cmd_name(&shell_engine_cmds[i]));
		if (help == NULL) {
			putchar('\n');
			continue;
		}
		printf("  : ");
		subcmd_text_print(help, 2 * 2 + longest + 2);
	}
	fflush(stdout);
}

/* Zephyr's "help" without arguments (subsys/shell/shell_cmds.c). */
static int cmd_help(const struct shell *sh, size_t argc, char **argv)
{
	(void)sh;
	(void)argc;
	(void)argv;

	shell_engine_help();
	return 0;
}

SHELL_CMD_ARG_REGISTER(help, NULL, "Prints the help message.", cmd_help, 1, 0);

int shell_engine_execute(char *line)
{
	const char *argv[SHELL_ENGINE_ARGC_MAX + 2];
	const struct shell_engine_cmd *cmd;
	size_t argc;
	char quote;

	quote = z_shell_make_argv(&argc, argv, line, SHELL_ENGINE_ARGC_MAX + 1);
	if (argc == 0) {
		return 0;
	}
	if (quote != 0) {
		fprintf(stderr, "not terminated: %c\n", quote);
		return 1;
	}
	argv[argc] = NULL;

	cmd = find(argv[0]);
	if (cmd == NULL) {
		fprintf(stderr, "%s%s\n", argv[0], MSG_CMD_NOT_FOUND);
		return 1;
	}

	/* Zephyr's shell: before each command (CONFIG_SHELL_GETOPT). */
	sys_getopt_init();

	if (cmd->root != NULL) {
		return z_shell_cmd_main(cmd->root, (int)argc, (char **)argv);
	}
	return cmd->main((int)argc, (char **)argv);
}

/* Completion (tab_prepare() and z_shell_get_last_command() of Zephyr's
 * subsys/shell/shell.c and shell_utils.c, with CONFIG_SHELL_WILDCARD) ------*/

struct completion {
	bool root;                        /* the candidates are the root commands */
	struct shell_static_entry parent; /* else the subcommands of this one */
	struct shell_static_entry dloc;   /* a dynamic subcommand */
	const char *argv[SHELL_ENGINE_ARGC_MAX + 1];
	char line[]; /* the words */
};

/* z_shell_cmd_get() for PARENT's IDX-th subcommand, a dynamic one in DLOC. */
static const struct shell_static_entry *subcmd_get(const struct shell_static_entry *parent,
						   size_t idx, struct shell_static_entry *dloc)
{
	if (parent->subcmd == NULL) {
		return NULL;
	}
	if (parent->subcmd->is_dynamic) {
		parent->subcmd->dynamic_get(idx, dloc);
		return dloc->syntax != NULL ? dloc : NULL;
	}
	return parent->subcmd->entry[idx].syntax != NULL ? &parent->subcmd->entry[idx] : NULL;
}

/* z_shell_find_cmd(): the subcommand WORD of PARENT (the root commands for
 * NULL; a command of the table without a root entry has no subcommands).
 */
static const struct shell_static_entry *
complete_find(struct completion *c, const struct shell_static_entry *parent, const char *word)
{
	const struct shell_static_entry *entry;
	struct shell_static_entry copy;

	if (parent == NULL) {
		const struct shell_engine_cmd *cmd = find(word);

		if (cmd == NULL || cmd->root != NULL) {
			return cmd != NULL ? cmd->root : NULL;
		}
		memset(&c->dloc, 0, sizeof(c->dloc));
		c->dloc.syntax = cmd->name;
		return &c->dloc;
	}
	/* PARENT may be DLOC, which the dynamic set rewrites. */
	copy = *parent;
	for (size_t idx = 0; (entry = subcmd_get(&copy, idx, &c->dloc)) != NULL; idx++) {
		if (strcmp(word, entry->syntax) == 0) {
			return entry;
		}
	}
	return NULL;
}

void *shell_engine_complete_begin(const char *line, size_t len, const char **word)
{
	const struct shell_static_entry *entry = NULL;
	struct completion *c;
	size_t argc;
	size_t search;
	size_t idx = 0;
	bool space;

	c = calloc(1, sizeof(*c) + len + 1);
	if (c == NULL) {
		return NULL;
	}
	memcpy(c->line, line, len);
	/* A word not followed by white space is the one being completed. */
	space = len > 0 && isspace((unsigned char)line[len - 1]) != 0;
	(void)z_shell_make_argv(&argc, c->argv, c->line, SHELL_ENGINE_ARGC_MAX);
	c->argv[argc] = NULL;

	if (argc == 0 || (!space && argc == 1)) {
		c->root = true;
		*word = c->argv[0];
		return c;
	}

	/* The deepest command that the words name; a word with a wildcard is
	 * passed over.
	 */
	search = space ? argc : argc - 1;
	while (idx < search) {
		const struct shell_static_entry *prev = entry;

		if (strchr(c->argv[idx], '?') != NULL || strchr(c->argv[idx], '*') != NULL) {
			idx++;
			continue;
		}
		entry = complete_find(c, entry, c->argv[idx]);
		if (entry == NULL) {
			entry = prev;
			break;
		}
		idx++;
	}
	if (entry == NULL) {
		free(c);
		return NULL;
	}
	c->parent = *entry;
	*word = c->argv[idx];
	return c;
}

const char *shell_engine_complete_get(void *state, size_t idx)
{
	struct completion *c = state;
	const struct shell_static_entry *entry;

	if (c->root) {
		return idx < shell_engine_cmd_count ? cmd_name(&shell_engine_cmds[idx]) : NULL;
	}
	entry = subcmd_get(&c->parent, idx, &c->dloc);
	return entry != NULL ? entry->syntax : NULL;
}

void shell_engine_complete_end(void *state)
{
	free(state);
}

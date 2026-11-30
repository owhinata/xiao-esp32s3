/* SPDX-License-Identifier: MIT */
/* The line editor of a shell session.  cli.c uses neither the kernel nor
 * the SDK nor the shell's command table: the session's task feeds it the
 * received characters and gives it a function that writes to the terminal,
 * one that runs a line and, for Tab, the completion's source.
 *
 * The keys and the display are those of Zephyr's shell (subsys/shell/
 * shell.c, shell_ops.c) as the Zephyr build configures it
 * (CONFIG_SHELL_METAKEYS, CONFIG_SHELL_TAB, CONFIG_SHELL_TAB_AUTOCOMPLETION,
 * CONFIG_SHELL_BACKSPACE_MODE_DELETE, CONFIG_SHELL_HISTORY, VT100 commands
 * on, colors off):
 *
 * - A printable character is inserted at the cursor (in overwrite mode it
 *   replaces the one under the cursor).  Characters beyond CLI_LINE_MAX are
 *   dropped.
 * - Left, Right (VT100 "ESC [ D", "ESC [ C", or "ESC O D", "ESC O C"),
 *   Ctrl-B, Ctrl-F: one character (also with a modifier, "ESC [ 1 ; 5 C");
 *   Alt-b, Alt-f ("ESC b", "ESC f"): over a word of letters and digits, as
 *   Zephyr's shell counts it (Alt-b stops at the character before the word,
 *   Alt-f at the one after it); Home ("ESC [ H", "ESC [ 1 ~", "ESC O H"),
 *   Ctrl-A: the start; End ("ESC [ F", "ESC [ 4 ~", "ESC O F"), Ctrl-E: the
 *   end.
 * - Backspace (0x08) and Delete (0x7f): the character before the cursor;
 *   the Delete key ("ESC [ 3 ~") and Ctrl-D: the one under it; Ctrl-W: the
 *   word before the cursor (spaces, then up to the previous space); Ctrl-K:
 *   from the cursor to the end; Ctrl-U: the whole line.
 * - Insert ("ESC [ 2 ~", "ESC [ L"): switches between insert and overwrite.
 * - Ctrl-L: clears the screen and writes the prompt and the line again.
 * - Up, Down ("ESC [ A", "ESC [ B", "ESC O A", "ESC O B"), Ctrl-P, Ctrl-N:
 *   the lines entered before (the last ones that fit CLI_HISTORY_SIZE
 *   bytes; a line equal to the previous one or an empty one is not kept);
 *   Down after the newest gives an empty line.  The cursor
 *   goes to the end of the line.
 * - Tab: completes the word that the completion's source (struct
 *   cli_completion) finds in the text before the cursor: with one candidate
 *   it adds the rest of it and a space (or steps over the space that
 *   follows); with several it lists them in columns below the line ("  name"
 *   padded to the longest + 2, as many as fit 80 columns), writes the prompt
 *   and the line again and adds what all of them share; with none it does
 *   nothing.  Nothing either when the line is full.
 * - Ctrl-C: drops the line ("^C" and a new prompt); CR, LF or CR LF end it
 *   (the cursor moves to the end first).  The other control characters and
 *   escape sequences are ignored.
 *
 * The terminal is taken to be 80 columns wide with automatic margins
 * (Zephyr: CONFIG_SHELL_DEFAULT_TERMINAL_WIDTH=80; no "resize"): a line
 * longer than a row continues on the next ones, and the cursor moves across
 * them with VT100 "ESC [ n A/B/C/D".  What a key writes is kept small and
 * written at once (CLI_OUT_SIZE bytes at a time): a move writes only the
 * cursor movement, an insertion or a deletion in the line writes the line
 * from the cursor to its end and moves back; the whole line (from just
 * after the prompt, "ESC [ J" first) is written again only for the
 * history, and the prompt only for Ctrl-L and after the list of
 * candidates.
 */

#ifndef COMMON_COMPAT_INTERNAL_CLI_H
#define COMMON_COMPAT_INTERNAL_CLI_H

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

/* Characters in a line, without the terminating null (Zephyr:
 * CONFIG_SHELL_CMD_BUFF_SIZE=512 with it).
 */
#define CLI_LINE_MAX     511
/* Lines entered before, with their nulls (Zephyr: CONFIG_SHELL_HISTORY_BUFFER=512). */
#define CLI_HISTORY_SIZE 512
/* The bytes for the terminal that are gathered before a write. */
#define CLI_OUT_SIZE     64

/* The source of Tab's candidates (shell_engine.h: the engine's commands). */
struct cli_completion {
	/* Starts a completion of the LEN characters of LINE before the cursor
	 * (not null-terminated).  Returns the candidates' state, or NULL when
	 * there is nothing to complete there; *WORD is the part of the word
	 * being completed that has been typed (as split into words, NULL for
	 * none), valid until end().
	 */
	void *(*begin)(const char *line, size_t len, const char **word);
	/* The IDX-th name that may complete the word (those that do not start
	 * with it are skipped), or NULL after the last.  The names stay valid
	 * until end().
	 */
	const char *(*get)(void *state, size_t idx);
	void (*end)(void *state);
};

struct cli {
	const char *prompt;
	/* Writes to the terminal. */
	void (*write)(void *ctx, const char *text, size_t len);
	/* Runs a line that has ended (changes it in place). */
	void (*execute)(void *ctx, char *line);
	const struct cli_completion *completion; /* or NULL: Tab does nothing */
	void *ctx;
	char line[CLI_LINE_MAX + 1]; /* null-terminated */
	uint16_t len;
	uint16_t pos; /* the cursor, 0 to len */
	uint16_t prompt_len;
	uint16_t history_len; /* bytes used */
	uint16_t history_pos; /* 0: the line being typed, n: the n-th newest */
	char last;            /* the previous character, to take CR LF as one end of line */
	uint8_t esc;          /* where in an escape sequence */
	uint8_t esc_param;    /* the first parameter of a CSI sequence */
	bool overwrite;
	uint8_t out_len;
	char out[CLI_OUT_SIZE];
	char history[CLI_HISTORY_SIZE]; /* lines with their nulls, the oldest first */
};

/* COMPLETION may be NULL. */
void cli_init(struct cli *cli, const char *prompt,
	      void (*write)(void *ctx, const char *text, size_t len),
	      void (*execute)(void *ctx, char *line), const struct cli_completion *completion,
	      void *ctx);

/* Writes the prompt and what has been typed so far, with the cursor where
 * it was (after the terminal connects, for example).
 */
void cli_prompt(struct cli *cli);

/* Takes one received character (see above); at the end of a non-empty or
 * empty line, runs it with execute, then writes the prompt.
 */
void cli_input(struct cli *cli, char c);

#endif /* COMMON_COMPAT_INTERNAL_CLI_H */

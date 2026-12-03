/* SPDX-License-Identifier: MIT */
/* The line editor of a shell session (cli.h).  The editing follows
 * Zephyr's subsys/shell/shell.c (state_collect(), the metakeys, tab_handle())
 * and shell_ops.c (the cursor and the reprints over the rows of an 80-column
 * terminal).
 */
#include <ctype.h>
#include <stdbool.h>
#include <string.h>
#include "cli.h"

#define CHAR_CTRL_A    0x01
#define CHAR_CTRL_B    0x02
#define CHAR_CTRL_C    0x03
#define CHAR_CTRL_D    0x04
#define CHAR_CTRL_E    0x05
#define CHAR_CTRL_F    0x06
#define CHAR_BACKSPACE 0x08
#define CHAR_TAB       0x09
#define CHAR_CTRL_K    0x0b
#define CHAR_CTRL_L    0x0c
#define CHAR_CTRL_N    0x0e
#define CHAR_CTRL_P    0x10
#define CHAR_CTRL_U    0x15
#define CHAR_CTRL_W    0x17
#define CHAR_ESC       0x1b
#define CHAR_DELETE    0x7f

/* CONFIG_SHELL_DEFAULT_TERMINAL_WIDTH of the Zephyr build. */
#define TERMINAL_WIDTH 80

/* The states of cli->esc. */
enum {
	ESC_NONE,
	ESC_START,    /* after ESC */
	ESC_CSI,      /* after ESC [ or ESC O: the first parameter */
	ESC_CSI_REST, /* after its ';': until the final byte */
};

/* VT100: erase from the cursor to the end of the screen; clear the screen
 * and go to its top left corner.
 */
#define VT100_ERASE_EOS "\x1b[J"
#define VT100_CLEAR     "\x1b[H\x1b[2J"

/* Output, gathered in cli->out --------------------------------------------*/

static void flush(struct cli *cli)
{
	if (cli->out_len > 0) {
		cli->write(cli->ctx, cli->out, cli->out_len);
		cli->out_len = 0;
	}
}

static void put(struct cli *cli, const char *text, size_t len)
{
	while (len > 0) {
		size_t n = sizeof(cli->out) - cli->out_len;

		n = len < n ? len : n;
		memcpy(cli->out + cli->out_len, text, n);
		cli->out_len += n;
		text += n;
		len -= n;
		if (cli->out_len == sizeof(cli->out)) {
			flush(cli);
		}
	}
}

static void put_string(struct cli *cli, const char *text)
{
	put(cli, text, strlen(text));
}

/* "ESC [ n FINAL" (n left out for 1). */
static void put_csi(struct cli *cli, unsigned int n, char final)
{
	char buf[8];
	size_t i = sizeof(buf);

	buf[--i] = final;
	if (n != 1) {
		do {
			buf[--i] = (char)('0' + n % 10);
			n /= 10;
		} while (n > 0);
	}
	buf[--i] = '[';
	buf[--i] = CHAR_ESC;
	put(cli, buf + i, sizeof(buf) - i);
}

/* z_shell_op_cursor_vert_move(): up for DELTA > 0. */
static void vert_move(struct cli *cli, int delta)
{
	if (delta != 0) {
		put_csi(cli, (unsigned int)(delta > 0 ? delta : -delta), delta > 0 ? 'A' : 'B');
	}
}

/* z_shell_op_cursor_horiz_move(): right for DELTA > 0. */
static void horiz_move(struct cli *cli, int delta)
{
	if (delta != 0) {
		put_csi(cli, (unsigned int)(delta > 0 ? delta : -delta), delta > 0 ? 'C' : 'D');
	}
}

/* z_cursor_next_line_move() */
static void next_line(struct cli *cli)
{
	put(cli, "\r\n", 2);
}

/* The cursor over the rows ------------------------------------------------*/

/* The row and the column (from 0) of the line's position POS. */
static int row_of(const struct cli *cli, size_t pos)
{
	return (int)((pos + cli->prompt_len) / TERMINAL_WIDTH);
}

static int col_of(const struct cli *cli, size_t pos)
{
	return (int)((pos + cli->prompt_len) % TERMINAL_WIDTH);
}

/* z_shell_cursor_in_empty_line(): the cursor at the start of a row. */
static bool cursor_in_empty_line(const struct cli *cli)
{
	return col_of(cli, cli->pos) == 0;
}

/* full_line_cmd(): the line ends at the end of a row. */
static bool full_line(const struct cli *cli)
{
	size_t n = (size_t)cli->len + cli->prompt_len;

	return n != 0 && n % TERMINAL_WIDTH == 0;
}

/* z_shell_op_cursor_move() */
static void cursor_move(struct cli *cli, int delta)
{
	size_t pos = (size_t)((int)cli->pos + delta);

	vert_move(cli, row_of(cli, cli->pos) - row_of(cli, pos));
	horiz_move(cli, col_of(cli, pos) - col_of(cli, cli->pos));
	cli->pos = (uint16_t)pos;
}

/* Writes the line from FROM to its end, the cursor being at FROM: a row
 * that has been filled is ended with "\r\n" before the next character (as
 * reprint_from_cursor() and z_shell_print_cmd()), so that a terminal
 * without automatic margins shows it too.  Then cli->pos is the end: when
 * the line ends at the end of a row, the cursor goes to the next one.
 */
static void put_from(struct cli *cli, size_t from)
{
	size_t start = from + cli->prompt_len;
	size_t end = (size_t)cli->len + cli->prompt_len;

	for (size_t k = start; k < end;) {
		size_t stop = (k / TERMINAL_WIDTH + 1) * TERMINAL_WIDTH;

		stop = stop < end ? stop : end;
		if (k != start && k % TERMINAL_WIDTH == 0) {
			next_line(cli);
		}
		put(cli, cli->line + (k - cli->prompt_len), stop - k);
		k = stop;
	}
	cli->pos = cli->len;
	if (start < end && full_line(cli)) {
		next_line(cli);
	}
}

/* reprint_from_cursor(): the line from the cursor, then back by DIFF. */
static void reprint_from_cursor(struct cli *cli, size_t diff, bool removed)
{
	if (removed) {
		put_string(cli, VT100_ERASE_EOS);
	}
	put_from(cli, cli->pos);
	cursor_move(cli, -(int)diff);
}

/* z_shell_print_prompt_and_cmd(): the prompt at the start of a row, the
 * line, and the cursor back where it was
 * (z_shell_op_cursor_position_synchronize()).
 */
static void prompt_and_line(struct cli *cli)
{
	uint16_t pos = cli->pos;

	put_string(cli, cli->prompt);
	put_from(cli, 0);
	cursor_move(cli, (int)pos - (int)cli->len);
}

/* Editing (shell_ops.c) ----------------------------------------------------*/

/* data_insert(): false, and the line unchanged, when the text does not fit. */
static bool data_insert(struct cli *cli, const char *text, size_t len)
{
	size_t after = cli->len - cli->pos;
	char *at = &cli->line[cli->pos];

	if (cli->len + len > CLI_LINE_MAX) {
		return false;
	}
	memmove(at + len, at, after + 1);
	memcpy(at, text, len);
	cli->len += len;
	reprint_from_cursor(cli, after, false);
	return true;
}

/* z_shell_op_char_insert(), char_replace() */
static void char_insert(struct cli *cli, char c)
{
	if (cli->overwrite && cli->pos != cli->len) {
		cli->line[cli->pos++] = c;
		put(cli, &c, 1);
		if (cursor_in_empty_line(cli)) {
			next_line(cli);
		}
		return;
	}
	data_insert(cli, &c, 1);
}

/* z_shell_op_char_delete() */
static void char_delete(struct cli *cli)
{
	size_t diff = cli->len - cli->pos;
	char *at = &cli->line[cli->pos];

	if (diff == 0) {
		return;
	}
	memmove(at, at + 1, diff);
	cli->len--;
	reprint_from_cursor(cli, diff - 1, true);
}

/* z_shell_op_char_backspace() */
static void char_backspace(struct cli *cli)
{
	if (cli->pos == 0) {
		return;
	}
	cursor_move(cli, -1);
	char_delete(cli);
}

/* z_shell_op_word_remove(): the spaces before the cursor, then the
 * characters up to the previous space.
 */
static void word_remove(struct cli *cli)
{
	size_t start = cli->pos;
	size_t n;

	while (start > 0 && cli->line[start - 1] == ' ') {
		start--;
	}
	while (start > 0 && cli->line[start - 1] != ' ') {
		start--;
	}
	n = cli->pos - start;
	if (n == 0) {
		return;
	}
	memmove(&cli->line[start], &cli->line[cli->pos], cli->len - cli->pos + 1);
	cli->len -= n;
	cursor_move(cli, -(int)n);
	reprint_from_cursor(cli, cli->len - cli->pos, true);
}

/* shift_calc(): the move to the next word boundary in direction SIGN, as
 * Zephyr's shell counts it (letters and digits make words).
 */
static int shift_calc(const struct cli *cli, int sign)
{
	bool found = false;
	int ret = 0;

	for (;;) {
		int idx = cli->pos + ret * sign;

		if ((idx == 0 && sign < 0) || (idx == cli->len && sign > 0)) {
			break;
		}
		if (isalnum((unsigned char)cli->line[idx]) != 0) {
			found = true;
		} else if (found) {
			break;
		}
		ret++;
	}
	return ret * sign;
}

static void cursor_home(struct cli *cli)
{
	cursor_move(cli, -(int)cli->pos);
}

static void cursor_end(struct cli *cli)
{
	cursor_move(cli, cli->len - cli->pos);
}

/* The line is TEXT, written from the start (history_handle()). */
static void line_replace(struct cli *cli, const char *text)
{
	cursor_home(cli);
	put_string(cli, VT100_ERASE_EOS);
	cli->len = (uint16_t)strlen(text);
	memcpy(cli->line, text, (size_t)cli->len + 1);
	put_from(cli, 0);
}

/* History ------------------------------------------------------------------*/

/* The start of the n-th newest line of the history (n >= 1), or NULL. */
static const char *history_get(const struct cli *cli, size_t n)
{
	size_t end = cli->history_len;

	while (end > 0) {
		size_t start = end - 1; /* at its null */

		while (start > 0 && cli->history[start - 1] != '\0') {
			start--;
		}
		if (--n == 0) {
			return &cli->history[start];
		}
		end = start;
	}
	return NULL;
}

static void history_add(struct cli *cli)
{
	size_t size = (size_t)cli->len + 1;
	const char *newest = history_get(cli, 1);

	if (cli->len == 0 || size > sizeof(cli->history) ||
	    (newest != NULL && strcmp(newest, cli->line) == 0)) {
		return;
	}
	/* Push the oldest lines out until the new one fits. */
	while (cli->history_len + size > sizeof(cli->history)) {
		size_t first = strlen(cli->history) + 1;

		memmove(cli->history, cli->history + first, cli->history_len - first);
		cli->history_len -= first;
	}
	memcpy(cli->history + cli->history_len, cli->line, size);
	cli->history_len += size;
}

static void history_step(struct cli *cli, bool older)
{
	const char *text;

	if (older) {
		text = history_get(cli, cli->history_pos + 1);
		if (text == NULL) {
			return;
		}
		cli->history_pos++;
	} else {
		if (cli->history_pos == 0) {
			return;
		}
		cli->history_pos--;
		text = cli->history_pos > 0 ? history_get(cli, cli->history_pos) : "";
	}
	line_replace(cli, text);
}

/* Tab (tab_handle()) -------------------------------------------------------*/

static bool is_candidate(const char *name, const char *word, size_t len)
{
	return name[0] != '\0' && strncmp(name, word, len) == 0;
}

/* tab_item_print() for each candidate, then the prompt and the line. */
static void options_print(struct cli *cli, void *state, const char *word, size_t word_len,
			  size_t longest)
{
	const struct cli_completion *comp = cli->completion;
	size_t width = longest + 2;
	size_t columns = (TERMINAL_WIDTH - 2) / width;
	size_t printed = 0;
	uint16_t pos = cli->pos;
	const char *name;

	/* Below the line's last row (Zephyr's shell lists from the cursor's). */
	cursor_end(cli);
	cli->pos = pos;
	columns = columns > 0 ? columns : 1;
	for (size_t idx = 0; (name = comp->get(state, idx)) != NULL; idx++) {
		if (!is_candidate(name, word, word_len)) {
			continue;
		}
		if (printed++ % columns == 0) {
			put(cli, "\r\n  ", 4);
		}
		put_string(cli, name);
		horiz_move(cli, (int)(width - strlen(name)));
	}
	next_line(cli);
	prompt_and_line(cli);
}

/* Not inlined into cli_input(), so that its frame is not on the stack
 * while a line runs.
 */
__attribute__((noinline)) static void tab(struct cli *cli)
{
	const struct cli_completion *comp = cli->completion;
	const char *word = NULL;
	const char *first = NULL;
	const char *name;
	size_t word_len;
	size_t count = 0;
	size_t longest = 0;
	size_t common = 0;
	void *state;

	if (comp == NULL || cli->len >= CLI_LINE_MAX) {
		return;
	}
	state = comp->begin(cli->line, cli->pos, &word);
	if (state == NULL) {
		return;
	}
	word = word != NULL ? word : "";
	word_len = strlen(word);
	for (size_t idx = 0; (name = comp->get(state, idx)) != NULL; idx++) {
		size_t len = strlen(name);
		size_t same = 0;

		if (!is_candidate(name, word, word_len)) {
			continue;
		}
		longest = len > longest ? len : longest;
		if (count++ == 0) {
			first = name;
			common = len;
			continue;
		}
		while (same < common && first[same] == name[same]) {
			same++;
		}
		common = same;
	}

	if (count == 1) {
		/* autocomplete(): the rest of the name, then a space; neither
		 * when the rest does not fit in the line.
		 */
		if (common > word_len && !data_insert(cli, first + word_len, common - word_len)) {
			comp->end(state);
			return;
		}
		if (isspace((unsigned char)cli->line[cli->pos]) == 0) {
			data_insert(cli, " ", 1);
		} else {
			cursor_move(cli, 1);
		}
	} else if (count > 1) {
		/* tab_options_print(), partial_autocomplete() */
		options_print(cli, state, word, word_len, longest);
		if (common > word_len) {
			data_insert(cli, first + word_len, common - word_len);
		}
	}
	comp->end(state);
}

/* Keys ---------------------------------------------------------------------*/

static void line_end(struct cli *cli)
{
	cursor_end(cli);
	if (!cursor_in_empty_line(cli)) {
		next_line(cli);
	}
	flush(cli);
	history_add(cli);
	cli->history_pos = 0;
	cli->execute(cli->ctx, cli->line);
	cli->len = 0;
	cli->pos = 0;
	cli->line[0] = '\0';
	prompt_and_line(cli);
}

static void line_drop(struct cli *cli)
{
	cursor_end(cli);
	put_string(cli, "^C\r\n");
	cli->len = 0;
	cli->pos = 0;
	cli->line[0] = '\0';
	cli->history_pos = 0;
	prompt_and_line(cli);
}

/* The final byte FINAL of "ESC [ ..." or "ESC O ...". */
static void sequence_end(struct cli *cli, char final)
{
	switch (final) {
	case 'A':
		history_step(cli, true);
		break;
	case 'B':
		history_step(cli, false);
		break;
	case 'C':
		if (cli->pos < cli->len) {
			cursor_move(cli, 1);
		}
		break;
	case 'D':
		if (cli->pos > 0) {
			cursor_move(cli, -1);
		}
		break;
	case 'H':
		cursor_home(cli);
		break;
	case 'F':
		cursor_end(cli);
		break;
	case 'L':
		cli->overwrite = !cli->overwrite;
		break;
	case '~':
		switch (cli->esc_param) {
		case 1:
			cursor_home(cli);
			break;
		case 2:
			cli->overwrite = !cli->overwrite;
			break;
		case 3:
			char_delete(cli);
			break;
		case 4:
			cursor_end(cli);
			break;
		default:
			break;
		}
		break;
	default:
		break;
	}
}

/* Returns true if C belonged to an escape sequence. */
static bool escape_input(struct cli *cli, char c)
{
	switch (cli->esc) {
	case ESC_START:
		/* ESC [ (CSI) or ESC O (SS3, the keys in application mode);
		 * anything else ends the sequence (Alt + key).
		 */
		if (c == '[' || c == 'O') {
			cli->esc = ESC_CSI;
			cli->esc_param = 0;
			return true;
		}
		cli->esc = ESC_NONE;
		if (c == 'b' || c == 'f') {
			cursor_move(cli, shift_calc(cli, c == 'b' ? -1 : 1));
		}
		return true;
	case ESC_CSI:
	case ESC_CSI_REST:
		/* Parameters and intermediates until the final byte. */
		if (c >= 0x40 && c <= 0x7e) {
			cli->esc = ESC_NONE;
			sequence_end(cli, c);
		} else if (c < 0x20 || c > 0x3f) {
			cli->esc = ESC_NONE; /* not a sequence after all */
		} else if (cli->esc == ESC_CSI && c >= '0' && c <= '9') {
			unsigned int n = cli->esc_param * 10u + (unsigned int)(c - '0');

			cli->esc_param = (uint8_t)(n < 100u ? n : 100u);
		} else {
			cli->esc = ESC_CSI_REST;
		}
		return true;
	default:
		if (c == CHAR_ESC) {
			cli->esc = ESC_START;
			return true;
		}
		return false;
	}
}

static void key_input(struct cli *cli, char c, char last)
{
	switch (c) {
	case '\n':
		if (last == '\r') {
			break; /* the LF of a CR LF */
		}
		__attribute__((fallthrough));
	case '\r':
		line_end(cli);
		break;
	case CHAR_BACKSPACE:
	case CHAR_DELETE:
		char_backspace(cli);
		break;
	case CHAR_TAB:
		tab(cli);
		break;
	case CHAR_CTRL_A:
		cursor_home(cli);
		break;
	case CHAR_CTRL_B:
		sequence_end(cli, 'D');
		break;
	case CHAR_CTRL_C:
		line_drop(cli);
		break;
	case CHAR_CTRL_D:
		char_delete(cli);
		break;
	case CHAR_CTRL_E:
		cursor_end(cli);
		break;
	case CHAR_CTRL_F:
		sequence_end(cli, 'C');
		break;
	case CHAR_CTRL_K:
		cli->len = cli->pos;
		cli->line[cli->len] = '\0';
		put_string(cli, VT100_ERASE_EOS);
		break;
	case CHAR_CTRL_L:
		put_string(cli, VT100_CLEAR);
		prompt_and_line(cli);
		break;
	case CHAR_CTRL_N:
		history_step(cli, false);
		break;
	case CHAR_CTRL_P:
		history_step(cli, true);
		break;
	case CHAR_CTRL_U:
		cursor_home(cli);
		cli->len = 0;
		cli->line[0] = '\0';
		put_string(cli, VT100_ERASE_EOS);
		break;
	case CHAR_CTRL_W:
		word_remove(cli);
		break;
	default:
		if (c >= ' ' && c < CHAR_DELETE) {
			char_insert(cli, c);
		}
		break;
	}
}

/* The interface ------------------------------------------------------------*/

void cli_init(struct cli *cli, const char *prompt,
	      void (*write)(void *ctx, const char *text, size_t len),
	      void (*execute)(void *ctx, char *line), const struct cli_completion *completion,
	      void *ctx)
{
	memset(cli, 0, sizeof(*cli));
	cli->prompt = prompt;
	cli->prompt_len = (uint16_t)strlen(prompt);
	cli->write = write;
	cli->execute = execute;
	cli->completion = completion;
	cli->ctx = ctx;
}

void cli_prompt(struct cli *cli)
{
	prompt_and_line(cli);
	flush(cli);
}

void cli_input(struct cli *cli, char c)
{
	char last = cli->last;

	cli->last = c;
	if (!escape_input(cli, c)) {
		key_input(cli, c, last);
	}
	flush(cli);
}

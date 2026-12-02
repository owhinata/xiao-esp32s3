/* SPDX-License-Identifier: Apache-2.0 */
/* The "kv" command: set, sethex, get and delete on the key-value store
 * (common/services/kv, kv_store.h) and "kv wipe confirm", which erases the
 * whole store (kv_store_wipe()).  The word "confirm" is required, so that a
 * mistyped "kv" line does not erase the calibration and the Wi-Fi
 * credentials.  The keys of the firmware (kv_store_key_allowed()) are
 * refused.  With the stored Wi-Fi credentials (CONFIG_WIFI_CREDENTIALS),
 * the wipe also empties their SSID cache (wifi_credentials_delete_all():
 * on the erased store each delete finds nothing to write and uncaches the
 * entry), which otherwise keeps the erased networks until a restart.
 */
#include <errno.h>
#include <string.h>
#include <zephyr/shell/shell.h>
#include <zephyr/sys/util.h>
#ifdef CONFIG_WIFI_CREDENTIALS
#include <zephyr/net/wifi_credentials.h>
#endif
#include "kv_store.h"

static int cmd_set(const struct shell *sh, size_t argc, char **argv)
{
	int ret;

	ARG_UNUSED(argc);
	if (!kv_store_key_allowed(argv[1])) {
		shell_error(sh, "Reserved key");
		return -EACCES;
	}
	ret = kv_store_set(argv[1], argv[2], strlen(argv[2]));
	if (ret) {
		shell_error(sh, "KV write failed: %d", ret);
	} else {
		shell_print(sh, "Saved");
	}
	return ret;
}

static int cmd_sethex(const struct shell *sh, size_t argc, char **argv)
{
	uint8_t value[KV_STORE_VALUE_MAX];
	size_t chars = strlen(argv[2]);
	size_t len;
	int ret;

	ARG_UNUSED(argc);
	if (!kv_store_key_allowed(argv[1])) {
		shell_error(sh, "Reserved key");
		return -EACCES;
	}
	if (!chars || chars % 2 || chars > sizeof(value) * 2) {
		shell_error(sh, "Expected 1-128 bytes as hexadecimal pairs");
		return -EINVAL;
	}
	len = hex2bin(argv[2], chars, value, sizeof(value));
	if (len != chars / 2) {
		shell_error(sh, "Invalid hexadecimal value");
		return -EINVAL;
	}
	ret = kv_store_set(argv[1], value, len);
	if (ret) {
		shell_error(sh, "KV write failed: %d", ret);
	} else {
		shell_print(sh, "Saved");
	}
	return ret;
}

static int cmd_get(const struct shell *sh, size_t argc, char **argv)
{
	uint8_t value[KV_STORE_VALUE_MAX];
	char hex[2 * KV_STORE_VALUE_MAX + 1];
	ssize_t len;

	ARG_UNUSED(argc);
	if (!kv_store_key_allowed(argv[1])) {
		shell_error(sh, "Reserved key");
		return -EACCES;
	}
	len = kv_store_get(argv[1], value, sizeof(value));
	if (len < 0) {
		shell_error(sh, "KV read failed: %d", (int)len);
		return (int)len;
	}
	bin2hex(value, len, hex, sizeof(hex));
	shell_print(sh, "%s", hex);
	return 0;
}

static int cmd_delete(const struct shell *sh, size_t argc, char **argv)
{
	int ret;

	ARG_UNUSED(argc);
	if (!kv_store_key_allowed(argv[1])) {
		shell_error(sh, "Reserved key");
		return -EACCES;
	}
	ret = kv_store_delete(argv[1]);
	if (ret) {
		shell_error(sh, "KV delete failed: %d", ret);
	} else {
		shell_print(sh, "Deleted");
	}
	return ret;
}

static int cmd_wipe(const struct shell *sh, size_t argc, char **argv)
{
	int ret;

	ARG_UNUSED(argc);
	if (strcmp(argv[1], "confirm") != 0) {
		shell_error(sh, "Type \"kv wipe confirm\" to erase all keys and Wi-Fi credentials");
		return -EINVAL;
	}
	ret = kv_store_wipe();
#ifdef CONFIG_WIFI_CREDENTIALS
	if (ret == 0) {
		ret = wifi_credentials_delete_all();
	}
#endif
	if (ret) {
		shell_error(sh, "KV wipe failed: %d", ret);
	} else {
		shell_print(sh, "Erased");
	}
	return ret;
}

SHELL_STATIC_SUBCMD_SET_CREATE(
	kv_commands,
	SHELL_CMD_ARG(set, NULL, "Store a text value: <key> <value>", cmd_set,
		      3, 0),
	SHELL_CMD_ARG(sethex, NULL, "Store hex bytes: <key> <hex>", cmd_sethex,
		      3, 0),
	SHELL_CMD_ARG(get, NULL, "Print a value as hex: <key>", cmd_get, 2, 0),
	SHELL_CMD_ARG(delete, NULL, "Delete a value: <key>", cmd_delete, 2, 0),
	SHELL_CMD_ARG(wipe, NULL, "Erase the whole store (also Wi-Fi credentials): confirm",
		      cmd_wipe, 2, 0),
	SHELL_SUBCMD_SET_END);
SHELL_CMD_REGISTER(kv, &kv_commands, "Application key-value storage", NULL);

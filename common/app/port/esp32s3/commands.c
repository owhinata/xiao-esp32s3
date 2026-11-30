/* SPDX-License-Identifier: MIT */
/*
 * The table of all the commands of the shell (shell_engine_cmds[],
 * common/compat/include/shell_engine.h): the counterpart of
 * rp2040-connect's app/port/pico_sdk/commands.c.
 */
#include <stddef.h>

#include "shell_engine.h"

/*
 * "help" of the shell engine
 * (common/compat/shell_engine/shell_engine.c) and the commands of
 * common/shell, one directory each: "dmesg" (dmesg/dmesg_shell.c),
 * the generic commands of kernel/kernel_shell.c ("date" reads
 * common/compat/port/esp32s3/zephyr_sys_clock.c, "fault" the record of
 * port/fault_record.h) and this board's "version", "free" and "ps" of
 * kernel/port/esp32s3/kernel_shell_esp32s3.c, "wifi" (wifi/wifi_shell.c with "wifi cred"
 * of wifi/wifi_credentials_shell.c, on common/compat/port/esp32s3/zephyr_net_wifi.c),
 * "ifconfig" (net/ifconfig_shell.c, on the interface that
 * common/compat/port/esp32s3/zephyr_net_wifi.c keeps), "kv" (kv/kv_shell.c, on the
 * key-value store of common/services/kv and the flash of
 * common/compat/port/esp32s3/flash_kv_os.c), "ntp" (ntp/ntp_shell.c, on the time
 * synchronization of common/services/time_sync, which sets the
 * realtime clock of "date"), "zperf" (zperf/zperf_shell.c, on the iperf3
 * of common/compat/zperf_iperf3.c); and this board's "usb"
 * (common/shell/usb/usb_shell.c,
 * on the USB host of port/usb/host.h), "uac" (common/shell/uac/uac_shell.c,
 * on the USB audio input of port/usb/audio.h) and "ota"
 * (common/shell/ota/ota_shell.c, on the OTA slots of port/ota_slots.h).
 */
SHELL_ENGINE_CMD_DECLARE(bootsel);
SHELL_ENGINE_CMD_DECLARE(date);
SHELL_ENGINE_CMD_DECLARE(devmem);
SHELL_ENGINE_CMD_DECLARE(dmesg);
SHELL_ENGINE_CMD_DECLARE(fault);
SHELL_ENGINE_CMD_DECLARE(free);
SHELL_ENGINE_CMD_DECLARE(help);
SHELL_ENGINE_CMD_DECLARE(id);
SHELL_ENGINE_CMD_DECLARE(ifconfig);
SHELL_ENGINE_CMD_DECLARE(kv);
SHELL_ENGINE_CMD_DECLARE(ntp);
SHELL_ENGINE_CMD_DECLARE(ota);
SHELL_ENGINE_CMD_DECLARE(ps);
SHELL_ENGINE_CMD_DECLARE(reboot);
SHELL_ENGINE_CMD_DECLARE(sleep);
SHELL_ENGINE_CMD_DECLARE(uac);
SHELL_ENGINE_CMD_DECLARE(uptime);
SHELL_ENGINE_CMD_DECLARE(usb);
SHELL_ENGINE_CMD_DECLARE(version);
SHELL_ENGINE_CMD_DECLARE(wifi);
SHELL_ENGINE_CMD_DECLARE(zperf);

/* Sorted by name, as Zephyr's "help" lists them. */
const struct shell_engine_cmd shell_engine_cmds[] = {
    SHELL_ENGINE_CMD(bootsel),
    SHELL_ENGINE_CMD(date),
    SHELL_ENGINE_CMD(devmem),
    SHELL_ENGINE_CMD(dmesg),
    SHELL_ENGINE_CMD(fault),
    SHELL_ENGINE_CMD(free),
    SHELL_ENGINE_CMD(help),
    SHELL_ENGINE_CMD(id),
    SHELL_ENGINE_CMD(ifconfig),
    SHELL_ENGINE_CMD(kv),
    SHELL_ENGINE_CMD(ntp),
    SHELL_ENGINE_CMD(ota),
    SHELL_ENGINE_CMD(ps),
    SHELL_ENGINE_CMD(reboot),
    SHELL_ENGINE_CMD(sleep),
    SHELL_ENGINE_CMD(uac),
    SHELL_ENGINE_CMD(uptime),
    SHELL_ENGINE_CMD(usb),
    SHELL_ENGINE_CMD(version),
    SHELL_ENGINE_CMD(wifi),
    SHELL_ENGINE_CMD(zperf),
};

const size_t shell_engine_cmd_count = sizeof(shell_engine_cmds) / sizeof(shell_engine_cmds[0]);

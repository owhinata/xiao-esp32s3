/* SPDX-License-Identifier: MIT */
/* Zephyr's <zephyr/net/ethernet.h> (Ethernet), which the copy of Zephyr's
 * wifi_credentials_shell.c (common/shell/wifi, the "wifi cred" command)
 * includes but uses nothing of.  As in Zephyr, where the network headers
 * bring it through <zephyr/net/net_core.h>, it gives that file the
 * logging macros (LOG_MODULE_REGISTER()).  Part of the small Zephyr
 * compatibility layer of the port (common/compat).
 */

#ifndef COMMON_COMPAT_INCLUDE_ZEPHYR_NET_ETHERNET_H
#define COMMON_COMPAT_INCLUDE_ZEPHYR_NET_ETHERNET_H

#include <zephyr/logging/log.h>

#endif /* COMMON_COMPAT_INCLUDE_ZEPHYR_NET_ETHERNET_H */

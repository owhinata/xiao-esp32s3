/* SPDX-License-Identifier: MIT */
/* The part of the Wi-Fi profile (wifi_profile.c of
 * common/services/wifi_profile, which includes this header after its own
 * objects) for the OSes on the compatibility layer's generic kernel part
 * (FreeRTOS, ThreadX): the reconnection thread's ID, defined at the end of
 * that file by K_THREAD_DEFINE().
 * Zephyr's is a constant (../zephyr/wifi_profile_os.h); the compatibility
 * layer's K_THREAD_DEFINE() defines it without const, because the thread's
 * start (z_thread_static_start(), when the task "main" starts the thread)
 * stores the OS's thread handle in it, as on NuttX
 * (../nuttx/wifi_profile_os.h).
 */

#ifndef COMMON_SERVICES_WIFI_PROFILE_PORT_GENERIC_WIFI_PROFILE_OS_H
#define COMMON_SERVICES_WIFI_PROFILE_PORT_GENERIC_WIFI_PROFILE_OS_H

#include <zephyr/kernel.h>

extern k_tid_t wifi_reconnect_tid;

#endif /* COMMON_SERVICES_WIFI_PROFILE_PORT_GENERIC_WIFI_PROFILE_OS_H */

/* SPDX-License-Identifier: Apache-2.0 */
#ifndef COMMON_SERVICES_KV_INCLUDE_KV_STORE_H
#define COMMON_SERVICES_KV_INCLUDE_KV_STORE_H

#include <stdbool.h>
#include <stddef.h>
#include <sys/types.h>

#define KV_STORE_KEY_MAX   32
#define KV_STORE_VALUE_MAX 128

/* Keys contain ASCII letters, digits, '.', '-' or '_'. Values are binary.
 * A zero-length value is not supported. Data is stored without encryption.
 * All calls must run in thread context and return negative errno on failure.
 */
int kv_store_init(void);
int kv_store_set(const char *key, const void *value, size_t len);
/* Returns the value length; -ENOENT if absent, -ENOBUFS if too small. */
ssize_t kv_store_get(const char *key, void *value, size_t capacity);
int kv_store_delete(const char *key);

/* Whether a user (the "kv" command) may read, write or delete KEY: the keys
 * that start with "sys." are the firmware's own.  The store itself takes
 * every valid key.
 */
bool kv_store_key_allowed(const char *key);

/* Erase the whole key-value area, then initialize the settings on it again
 * (an empty store), all under the settings' lock.  0 or a negative errno.
 * The values and the Wi-Fi credentials that were read from the store
 * before (the IMU calibration, the credentials' SSID list) stay in memory
 * until the next start.  It is how the area is reused when it holds
 * something other than Zephyr's NVS (the NuttX build's earlier format, an
 * OpenMV file system, ...), which the builds on the compatibility layer's
 * settings do not erase on their own (<zephyr/storage/flash_map.h>).
 * The Zephyr build's is port/zephyr/kv_store_wipe.c (the settings'
 * partition through Zephyr's flash map); the NuttX, FreeRTOS and ThreadX
 * builds' is port/generic/kv_store_wipe.c (the area of the layer's flash
 * device, flash_kv_wipe()).
 */
int kv_store_wipe(void);

#endif

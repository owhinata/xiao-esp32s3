/* SPDX-License-Identifier: MIT */
/* kv_store_wipe() (kv_store.h) of the builds on the compatibility layer's
 * settings: erase the key-value area and start the settings again on the
 * empty area.
 *
 * The copy of Zephyr's settings (common/compat/subsys/settings) keeps its
 * state in settings_subsys_initialized (settings_init.c) and serializes its
 * calls with settings_lock (settings.c, settings_lock_take() of
 * settings_priv.h).  The wipe holds that lock from the erase until NVS is
 * mounted on the empty area, so no call of the settings, the key-value
 * store or the Wi-Fi credentials sees the area half erased or an NVS that
 * still points into the erased sectors.  Zephyr's k_mutex is recursive (so
 * is the layer's), which lets settings_subsys_init() take the lock again.
 */

#include <stdbool.h>

#include <zephyr/settings/settings.h>

#include "kv_store.h"
#include "flash_kv.h"
#include "settings_priv.h"

/* settings_init.c */
extern bool settings_subsys_initialized;

int kv_store_wipe(void)
{
	int ret, init;

	settings_lock_take();
	ret = flash_kv_wipe();
	/* Also after a failed erase: NVS must not keep its addresses into a
	 * sector that may have been erased.
	 */
	settings_subsys_initialized = false;
	init = settings_subsys_init();
	settings_lock_release();
	return ret ? ret : init;
}

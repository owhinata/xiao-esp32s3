/* SPDX-License-Identifier: MIT */
/*
 * The start of the services (app_init.h), in the order of rp2040-connect's
 * application start (app/app_init.c, app/app_main.c).
 */
#include <zephyr/kernel.h>
#include <zephyr/logging/log.h>
#include <zephyr/net/wifi_credentials.h>

#include "app_init.h"
#include "time_sync.h"
#include "wifi_profile.h"
#include "zephyr_compat.h"

LOG_MODULE_REGISTER(app_init, LOG_LEVEL_INF);

void app_init_post_kernel(void)
{
	(void)wifi_credentials_init();
}

static int thread_started(int ret, const char *name)
{
	if (ret < 0) {
		LOG_ERR("Could not start %s: %d", name, ret);
	}
	return ret;
}

int app_net_start(void)
{
	int sync = thread_started(K_THREAD_DEFINE_START(time_sync_tid), "time_sync_tid");
	int profile = thread_started(K_THREAD_DEFINE_START(wifi_reconnect_tid),
				     "wifi_reconnect_tid");
	int zperf = thread_started(K_THREAD_DEFINE_START(zperf_server_tid), "zperf_server_tid");

	/* Before wifi_profile_init(), so that the automatic connection's event is seen. */
	time_sync_init();
	if (profile == 0) {
		(void)wifi_profile_init();
	}
	return sync < 0 ? sync : profile < 0 ? profile : zperf;
}

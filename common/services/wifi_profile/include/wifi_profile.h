/* SPDX-License-Identifier: Apache-2.0 */
#ifndef COMMON_SERVICES_WIFI_PROFILE_INCLUDE_WIFI_PROFILE_H
#define COMMON_SERVICES_WIFI_PROFILE_INCLUDE_WIFI_PROFILE_H
#include <stdbool.h>
int wifi_profile_init(void);
void wifi_profile_pause_reconnect(void);
void wifi_profile_request_reconnect(void);
bool wifi_profile_connection_allowed(void);
#endif

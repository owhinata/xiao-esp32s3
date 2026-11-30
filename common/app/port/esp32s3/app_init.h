/* SPDX-License-Identifier: MIT */
/*
 * The application's part of the start-up that rp2040-connect has in
 * common/app (app_init.c, app_main.c), for this board: what src/main.c
 * calls to start the services of common/services and the iperf3 server.
 */
#ifndef APP_PORT_ESP32S3_APP_INIT_H
#define APP_PORT_ESP32S3_APP_INIT_H

/*
 * The stored networks ("wifi cred"): the initialization of the copy of
 * Zephyr's Wi-Fi credentials (wifi_credentials_init()), which reads their
 * SSIDs from the store, at the point of rp2040-connect's start where
 * Zephyr runs its SYS_INIT() (app_init_post_kernel() there).  Once, from a
 * thread, after kv_store_init().  A failure (the store closed) is logged;
 * the commands then fail.
 */
void app_init_post_kernel(void);

/*
 * The network applications and the automatic connection, as
 * rp2040-connect's app_threads_start() and app_main() start them: the
 * threads of the time synchronization (time_sync_tid), of the Wi-Fi
 * profile (wifi_reconnect_tid) and of the iperf3 server of "zperf tcp
 * download" (zperf_server_tid), in that order; then time_sync_init(), whose
 * thread from then on asks the NTP server (the default gateway) every 2 s
 * while connected, and wifi_profile_init(), which registers its hooks with
 * the driver and, with a network stored, has its thread connect to it 4 s
 * later (not when that thread did not start).  Once, from a thread, after
 * app_init_post_kernel() and net_wifi_start().  0, or the first negative
 * errno value of the three starts (each failure logged).
 */
int app_net_start(void);

#endif /* APP_PORT_ESP32S3_APP_INIT_H */

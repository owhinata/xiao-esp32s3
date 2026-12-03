/* SPDX-License-Identifier: MIT */
/* Thread priorities and stack sizes of the port, from the Zephyr build
 * (zephyr/app/usb-console and the Zephyr subsystems it enables): each
 * thread's Zephyr priority p as the OS's APP_PRIO_FROM_ZEPHYR(p), and its
 * Zephyr stack size.
 *
 * Zephyr: 16 cooperative (-16..-1) and 15 preemptible (0..14) application
 * priorities, idle at 15; a lower number runs first.  The OS's mapping
 * keeps the order.  As in the Zephyr build, interrupts have a stack of
 * their own (Zephyr's CONFIG_ISR_STACK_SIZE): a thread's stack only takes
 * the frame the hardware saves when it is interrupted.
 *
 * The OS part: "priorities_os.h", included first from the OS's directory
 * (common/compat/port/nuttx on NuttX), defines APP_PRIO_FROM_ZEPHYR(p), the
 * OS's priority of Zephyr's priority p (-16..14, keeping the order; with the
 * generic kernel part in z_os_prio_t's order, larger more urgent, whatever
 * the OS's own numbering), and the priorities and stacks of the OS's own
 * threads.  It may also set the stacks of the layer's own threads
 * (APP_STACK_SYSWORKQ, _NET_MGMT, _SENSOR_SHELL, _TELNET_SERVICE) to sizes
 * measured on that OS; common/compat and the OS's threads use these values.
 */

#ifndef COMMON_COMPAT_INCLUDE_PRIORITIES_H
#define COMMON_COMPAT_INCLUDE_PRIORITIES_H

#include "priorities_os.h"

/* Application threads (zephyr/app/usb-console and common/). */

/* common/services/wifi_profile/wifi_profile.c:187
 * K_THREAD_DEFINE(wifi_reconnect_tid, 2048, .., 8)
 */

#define APP_PRIO_WIFI_RECONNECT     APP_PRIO_FROM_ZEPHYR(8)
#ifndef APP_STACK_WIFI_RECONNECT
#define APP_STACK_WIFI_RECONNECT    2048
#endif

/* The NINA core's Wi-Fi thread (common/drivers/nina/include/nina_wifi.h):
 * K_THREAD_DEFINE() of common/drivers/nina/port/zephyr/nina_net.c,
 * nina_wifi_tid (2048, 8); the NuttX binding
 * (common/drivers/nina/port/nuttx/nina_netdev.c) starts it with these.
 */

#define APP_PRIO_NINA_WIFI          APP_PRIO_FROM_ZEPHYR(8)
#define APP_STACK_NINA_WIFI         2048

/* common/services/time_sync/time_sync.c:281 time_sync_tid (2048, 9) */

#define APP_PRIO_TIME_SYNC          APP_PRIO_FROM_ZEPHYR(9)
#ifndef APP_STACK_TIME_SYNC
#define APP_STACK_TIME_SYNC         2048
#endif

/* common/services/imu/imu_stream.c:557 imu_stream_tid (2048, 9) */

#define APP_PRIO_IMU_STREAM         APP_PRIO_FROM_ZEPHYR(9)
#define APP_STACK_IMU_STREAM        2048

/* common/drivers/lsm6dso/port/zephyr/lsm6dso_os.c:28 the "imu_fifo_worker" work queue,
 * K_PRIO_PREEMPT(10), WORK_Q_STACK_SIZE 2048.
 */

#define APP_PRIO_IMU_FIFO_WORKER    APP_PRIO_FROM_ZEPHYR(10)
#define APP_STACK_IMU_FIFO_WORKER   2048

/* common/services/imu/imu_raw_mqtt.c:369 imu_raw_mqtt_tid (2048, 11) */

#define APP_PRIO_IMU_RAW_MQTT       APP_PRIO_FROM_ZEPHYR(11)
#define APP_STACK_IMU_RAW_MQTT      2048

/* Zephyr's own threads ------------------------------------------------- */

/* main(): CONFIG_MAIN_THREAD_PRIORITY=0, CONFIG_MAIN_STACK_SIZE=2048.  The
 * OS's task that does what main() does (on NuttX the init task,
 * nuttx/apps/init).
 */

#define APP_PRIO_MAIN               APP_PRIO_FROM_ZEPHYR(0)
#define APP_STACK_MAIN              2048

/* shell_uart and shell_telnet: K_LOWEST_APPLICATION_THREAD_PRIO (14),
 * CONFIG_SHELL_STACK_SIZE=3072.  Shell commands run in the shell thread, so
 * the OS's shell sessions and the commands use this priority.
 */

#define APP_PRIO_SHELL              APP_PRIO_FROM_ZEPHYR(14)
#ifndef APP_STACK_SHELL
#define APP_STACK_SHELL             3072
#endif

/* sensor_shell_tid (drivers/sensor/sensor_shell_stream.c:38, named by the
 * Zephyr build's local patch 0006):
 * priority 0, CONFIG_SENSOR_SHELL_THREAD_STACK_SIZE=3072.
 */

#define APP_PRIO_SENSOR_SHELL       APP_PRIO_FROM_ZEPHYR(0)
#ifndef APP_STACK_SENSOR_SHELL
#define APP_STACK_SENSOR_SHELL      3072
#endif

/* sysworkq: the system work queue, CONFIG_SYSTEM_WORKQUEUE_PRIORITY -1
 * (cooperative), CONFIG_SYSTEM_WORKQUEUE_STACK_SIZE 1024.  The compatibility
 * layer's k_sys_work_q, which runs the LSM6DSO FIFO interrupt's work
 * (lsm6dso_os.c).  Above every application thread, as in Zephyr.
 */

#define APP_PRIO_SYSWORKQ           APP_PRIO_FROM_ZEPHYR(-1)
#ifndef APP_STACK_SYSWORKQ
#define APP_STACK_SYSWORKQ          1024
#endif

/* "RTIO WQ 0": subsys/rtio/rtio_workq.c, CONFIG_RTIO_WORKQ_THREADS_POOL_PRIO
 * 0, _STACK_SIZE 1280 (the Zephyr build's prj.conf; Zephyr's default of
 * 1024 leaves too little under the I2C controller's reset and its log
 * lines).  Runs the LSM6DSO's single RTIO reads (lsm6dso_rtio.c).
 */

#define APP_PRIO_RTIO_WQ            APP_PRIO_FROM_ZEPHYR(0)
#define APP_STACK_RTIO_WQ           1280

/* "net_mgmt": the network event thread (subsys/net/ip/net_mgmt.c,
 * CONFIG_NET_MGMT_EVENT_THREAD, priority -1 (cooperative),
 * CONFIG_NET_MGMT_EVENT_STACK_SIZE 2048); the compatibility layer's
 * zephyr_net_mgmt.c.  It runs the Wi-Fi event callbacks.
 */

#define APP_PRIO_NET_MGMT           APP_PRIO_FROM_ZEPHYR(-1)
#ifndef APP_STACK_NET_MGMT
#define APP_STACK_NET_MGMT          2048
#endif

/* "net_socket_service" (subsys/net/lib/sockets/sockets_service.c,
 * CONFIG_NET_SOCKETS_SERVICE_THREAD_PRIO 15, which Zephyr lowers to the
 * lowest application priority 14, CONFIG_NET_SOCKETS_SERVICE_STACK_SIZE
 * 2048): it accepts the Telnet clients (shell_telnet.c telnet_accept()).
 * The OS's Telnet server (on NuttX the "telnetd" task,
 * nuttx/apps/init/rp2040_telnet.c).
 */

#define APP_PRIO_TELNET_SERVICE     APP_PRIO_FROM_ZEPHYR(14)
#ifndef APP_STACK_TELNET_SERVICE
#define APP_STACK_TELNET_SERVICE    2048
#endif

/* common/compat/zperf_iperf3.c zperf_server_tid (2048, 14): the iperf3
 * server of "zperf tcp download", which runs in Zephyr's
 * net_socket_service thread (above) in the Zephyr build.
 */

#define APP_PRIO_ZPERF_SERVER       APP_PRIO_FROM_ZEPHYR(14)
#ifndef APP_STACK_ZPERF_SERVER
#define APP_STACK_ZPERF_SERVER      2048
#endif

#endif /* COMMON_COMPAT_INCLUDE_PRIORITIES_H */

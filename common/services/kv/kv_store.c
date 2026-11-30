/* SPDX-License-Identifier: Apache-2.0 */
#include <errno.h>
#include <string.h>
#include <zephyr/settings/settings.h>
#include "kv_store.h"

#define KV_PREFIX        "app_kv/"
#define KV_SYSTEM_PREFIX "sys."

bool kv_store_key_allowed(const char *key)
{
	return strncmp(key, KV_SYSTEM_PREFIX, sizeof(KV_SYSTEM_PREFIX) - 1) !=
	       0;
}

static int make_name(const char *key, char *name, size_t capacity)
{
	size_t len;

	if (!key) {
		return -EINVAL;
	}
	len = strnlen(key, KV_STORE_KEY_MAX + 1);
	if (!len || len > KV_STORE_KEY_MAX) {
		return -EINVAL;
	}
	for (size_t i = 0; i < len; i++) {
		char c = key[i];

		if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
		      (c >= '0' && c <= '9') || c == '_' || c == '-' ||
		      c == '.')) {
			return -EINVAL;
		}
	}
	if (sizeof(KV_PREFIX) + len > capacity) {
		return -ENAMETOOLONG;
	}
	memcpy(name, KV_PREFIX, sizeof(KV_PREFIX) - 1);
	memcpy(name + sizeof(KV_PREFIX) - 1, key, len + 1);
	return 0;
}

int kv_store_init(void)
{
	return settings_subsys_init();
}

int kv_store_set(const char *key, const void *value, size_t len)
{
	char name[sizeof(KV_PREFIX) + KV_STORE_KEY_MAX];
	int ret = make_name(key, name, sizeof(name));

	if (ret) {
		return ret;
	}
	if (!value || !len || len > KV_STORE_VALUE_MAX) {
		return -EINVAL;
	}
	ret = kv_store_init();
	if (ret) {
		return ret;
	}
	return settings_save_one(name, value, len);
}

ssize_t kv_store_get(const char *key, void *value, size_t capacity)
{
	char name[sizeof(KV_PREFIX) + KV_STORE_KEY_MAX];
	ssize_t len;
	int ret = make_name(key, name, sizeof(name));

	if (ret) {
		return ret;
	}
	if (!value || !capacity) {
		return -EINVAL;
	}
	ret = kv_store_init();
	if (ret) {
		return ret;
	}
	len = settings_load_one(name, value, capacity);
	if (len == 0) {
		return -ENOENT;
	}
	if (len > 0 && (size_t)len > capacity) {
		return -ENOBUFS;
	}
	return len;
}

int kv_store_delete(const char *key)
{
	char name[sizeof(KV_PREFIX) + KV_STORE_KEY_MAX];
	int ret = make_name(key, name, sizeof(name));

	if (ret) {
		return ret;
	}
	ret = kv_store_init();
	return ret ? ret : settings_delete(name);
}

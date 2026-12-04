/* Test-only Iris transport: exercise the real managed registration methods. */
#include <stdlib.h>
#include <string.h>
#include <stdio.h>
#include <stdint.h>
typedef struct {
  const char *event, *data;
  unsigned data_size;
  char *result;
  void *buffer, *length;
  unsigned buffer_count;
} ApiParam;
static int handles;
static char last_data[65536];
static char native_handle[128] = "0";
static int native_handle_status;
static void *test_pointer;
static uintptr_t last_pointer;
static int screen_mode, screen_releases;
void TestSetPointer(void *value) { test_pointer = value; }
uint64_t TestLastPointer(void) { return (uint64_t)last_pointer; }
void TestScreenMode(int value) { screen_mode = value; }
int TestScreenReleases(void) { return screen_releases; }
void TestSetNativeHandle(const char *value, int status) {
  snprintf(native_handle, sizeof(native_handle), "%s", value);
  native_handle_status = status;
}
const char *TestLastData(void) { return last_data; }
void *CreateIrisEventHandler(void *callback) { (void)callback; handles++; return malloc(1); }
void DestroyIrisEventHandler(void *handle) { if (handle) { handles--; free(handle); } }
int TestLiveHandles(void) { return handles; }
int CallIrisApi(void *engine, ApiParam *param) {
  (void)engine;
  snprintf(last_data, sizeof(last_data), "%s", param->data);
  if (strcmp(param->event, "RtcEngine_getNativeHandle") == 0) {
    snprintf(param->result, 65536, "{\"result\":%s}", native_handle);
    return native_handle_status;
  }
  if (strcmp(param->event, "RtcEngine_getScreenCaptureSources_f3e02cb") == 0) {
    if (screen_mode == 2) return -2;
    if (screen_mode) {
      snprintf(param->result, 65536, "{\"sources\":%llu,\"result\":false}", (unsigned long long)(uintptr_t)test_pointer);
    } else {
      snprintf(param->result, 65536,
        "{\"sources\":%llu,\"result\":[{\"type\":0,\"sourceId\":1,\"sourceName\":\"test\","
        "\"thumbImage\":{\"buffer\":%llu,\"length\":3,\"width\":1,\"height\":1}}]}",
        (unsigned long long)(uintptr_t)test_pointer, (unsigned long long)(uintptr_t)test_pointer);
    }
    return 0;
  }
  if (strcmp(param->event, "RtcEngine_releaseScreenCaptureSources") == 0 ||
      strcmp(param->event, "RtcEngine_setupLocalVideo_acc9c38") == 0 ||
      strcmp(param->event, "RtcEngine_setupRemoteVideo_acc9c38") == 0 ||
      strcmp(param->event, "RtcEngineEx_setupRemoteVideoEx_522a409") == 0) {
    last_pointer = (uintptr_t)((void **)param->buffer)[0];
    if (strcmp(param->event, "RtcEngine_releaseScreenCaptureSources") == 0) screen_releases++;
    strcpy(param->result, "{\"result\":0}");
    return 0;
  }
  if (strcmp(param->event, "RtcEngine_getLoopbackRecordingSources_89105d0") == 0) {
    if (strstr(param->data, "\"flags\":0")) return -2;
    strcpy(param->result, "{\"result\":[{\"appName\":\"中文播放器\",\"windowTitle\":\"测试\",\"processIds\":[7,4294967295],\"processCount\":2}]}");
    return 0;
  }
  if (strcmp(param->event, "MusicContentCenter_sendExtRequest_5651f34") == 0) {
    strcpy(param->result, "{\"result\":0,\"requestId\":\"ext-4538\"}");
    return 0;
  }
  /* A failed Native registration must not destroy another track's observer. */
  int result = strstr(param->data, "99") ? -2 : 0;
  sprintf(param->result, "{\"result\":%d}", result);
  return 0;
}

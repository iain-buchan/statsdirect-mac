// Records the access-control list a file has at the moment it is moved into place (rename, renamex_np), for the reliability audit
// R5 checks in Tests/test_data_files.py and Tests/test_excel_edges.py: every entry that limits reading or writing must already be
// on the file then, not added afterwards. Loaded with DYLD_INSERT_LIBRARIES into the test drivers only; it writes to the file
// named by STATSDIRECT_ACL_AT_MOVE and changes nothing about the move.
//
// It stays in the process the test starts. As it loads, it keeps the log's name and takes both variables out of the environment, so
// the driver's children (R, and the system programs R's launcher runs) neither load it nor write to the log. On GitHub's runners those
// system programs are arm64e and obey DYLD_INSERT_LIBRARIES, so an arm64 recorder handed down to them stopped R from starting (pull
// request 77, run 50510028962); with System Integrity Protection on, as on most Macs, they ignore the variable. Tests/acl-at-move-probe.c
// checks this on every Mac.
#include <limits.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/acl.h>

static char log_path[PATH_MAX];

__attribute__((constructor)) static void stay_in_driver(void) {
    const char *log = getenv("STATSDIRECT_ACL_AT_MOVE");
    if (log) strlcpy(log_path, log, sizeof log_path);
    unsetenv("STATSDIRECT_ACL_AT_MOVE");
    unsetenv("DYLD_INSERT_LIBRARIES");
}

static void record(const char *from) {
    FILE *out = log_path[0] ? fopen(log_path, "a") : NULL;
    if (!out) return;
    acl_t acl = acl_get_file(from, ACL_TYPE_EXTENDED);
    char *text = acl ? acl_to_text(acl, NULL) : NULL;
    fprintf(out, "moving %s\n%s--\n", from, text ? text : "");
    if (text) acl_free(text);
    if (acl) acl_free(acl);
    fclose(out);
}
static int recorded_rename(const char *from, const char *to) { record(from); return rename(from, to); }
static int recorded_renamex_np(const char *from, const char *to, unsigned int flags) { record(from); return renamex_np(from, to, flags); }
__attribute__((used)) static const struct { const void *replacement, *original; } interposers[] __attribute__((section("__DATA,__interpose"))) = {
    { (const void *)recorded_rename, (const void *)rename },
    { (const void *)recorded_renamex_np, (const void *)renamex_np },
};

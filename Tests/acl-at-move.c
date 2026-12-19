// Records the access-control list a file has at the moment it is moved into place (rename, renamex_np), for the reliability audit
// R5 checks in Tests/test_data_files.py and Tests/test_excel_edges.py: every entry that limits reading or writing must already be
// on the file then, not added afterwards. Loaded with DYLD_INSERT_LIBRARIES into the test drivers only; it writes to the file
// named by STATSDIRECT_ACL_AT_MOVE and changes nothing about the move.
#include <stdio.h>
#include <stdlib.h>
#include <sys/acl.h>

static void record(const char *from) {
    const char *log = getenv("STATSDIRECT_ACL_AT_MOVE");
    FILE *out = log ? fopen(log, "a") : NULL;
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

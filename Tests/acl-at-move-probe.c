// For the reliability audit R5 checks in Tests/test_data_files.py. Started with the recorder (Tests/acl-at-move.c) inserted, it
// starts itself again, and the child prints what it was given of the recorder's two variables. Both must be empty: the recorder stays
// in the process the test starts and is not handed down to that process's children, as R is to the data-file driver. Without the
// recorder's constructor the child prints both, so this fails on any Mac, not only where the system's own programs obey the variable.
#include <spawn.h>
#include <stdio.h>
#include <stdlib.h>
#include <sys/wait.h>

extern char **environ;

int main(int argc, char **argv) {
    if (argc > 1) {
        const char *inserted = getenv("DYLD_INSERT_LIBRARIES"), *log = getenv("STATSDIRECT_ACL_AT_MOVE");
        printf("%s|%s\n", inserted ? inserted : "", log ? log : "");
        return 0;
    }
    pid_t child;
    int status;
    char *arguments[] = { argv[0], "child", NULL };
    if (posix_spawn(&child, argv[0], NULL, NULL, arguments, environ) != 0 || waitpid(child, &status, 0) < 0) return 2;
    return WIFEXITED(status) ? WEXITSTATUS(status) : 3;
}

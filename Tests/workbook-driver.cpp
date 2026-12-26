#include <dlfcn.h>
#include <fstream>
#include <iostream>
#include <iterator>
#include <string>
int main(int argc, char** argv) {
    if (argc != 2) return 1;
    auto library = dlopen(argv[1], RTLD_NOW | RTLD_LOCAL);
    if (!library) { std::cerr << dlerror(); return 1; }
    auto invoke = (char*(*)(const char*))dlsym(library, "statsdirect_workbook");
    auto release = (void(*)(char*))dlsym(library, "statsdirect_workbook_free");
    auto copied = (char*(*)(const void*, long))dlsym(library, "statsdirect_workbook_copied_cells");
    if (!invoke || !release || !copied) return 1;
    std::string input;
    while (std::getline(std::cin, input)) {
        char* result;
        // "copied cells <file>": the file is what Excel puts on the clipboard, and its bytes go to the engine as the app passes them.
        if (input.rfind("copied cells ", 0) == 0) {
            std::ifstream file(input.substr(13), std::ios::binary);
            std::string copy((std::istreambuf_iterator<char>(file)), {});
            result = copied(copy.data(), copy.size());
        } else result = invoke(input.c_str());
        if (!result) return 2;
        std::cout << result << std::endl;
        release(result);
    }
}

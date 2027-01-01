#include <dlfcn.h>
#include <filesystem>
#include <mutex>
#include <cstdio>
#include "hostfxr.h"
#include "coreclr_delegates.h"
using paired_fn = int (*)(const double*, const double*, int, double, double*, int);
using named_paired_fn = int (*)(const double*, const double*, int, double, double*, int, const char*, const char*);
static named_paired_fn pairedNamed = nullptr;
using options_paired_fn = int (*)(const double*, const double*, int, double, double*, int, const char*, const char*, int);
static options_paired_fn pairedOptions = nullptr;
using report_fn = int (*)(char*, int);
static paired_fn paired = nullptr;
static report_fn report = nullptr;
using workbook_fn = char* (*)(const char*);
using free_fn = void (*)(char*);
static workbook_fn workbookRequest = nullptr;
static free_fn workbookFree = nullptr;
using copied_fn = char* (*)(const void*, long);
static copied_fn workbookCopied = nullptr;
static workbook_fn analysisRequest = nullptr;
static free_fn analysisFree = nullptr;
static workbook_fn operationRequest = nullptr;
static free_fn operationFree = nullptr;
static workbook_fn calculatorRequest = nullptr;
static free_fn calculatorFree = nullptr;
static workbook_fn rScriptRequest = nullptr;
static free_fn rScriptFree = nullptr;
static workbook_fn measurementRequest = nullptr;
static free_fn measurementFree = nullptr;
using formula_fn = char* (*)(const char*, const char*);
static formula_fn formulaRequest = nullptr;
static free_fn formulaFree = nullptr;
static std::once_flag initialized;
static void initialize() {
    Dl_info location{};
    dladdr((void*)&initialize, &location);
    auto directory = std::filesystem::path(location.dli_fname).parent_path();
    if (!std::filesystem::exists(directory / "StatsDirect.Headless.runtimeconfig.json"))
        directory = directory.parent_path() / "Resources/Engine";
    void* library = dlopen((directory / "dotnet/libhostfxr.dylib").c_str(), RTLD_NOW | RTLD_LOCAL);
    if (!library) { fprintf(stderr, "StatsDirect: %s\n", dlerror()); return; }
    auto init = (hostfxr_initialize_for_runtime_config_fn)dlsym(library, "hostfxr_initialize_for_runtime_config");
    auto get = (hostfxr_get_runtime_delegate_fn)dlsym(library, "hostfxr_get_runtime_delegate");
    auto close = (hostfxr_close_fn)dlsym(library, "hostfxr_close");
    if (!init || !get || !close) return;
    hostfxr_handle context = nullptr;
    const auto runtimeRoot = directory / "dotnet";
    hostfxr_initialize_parameters options{sizeof(hostfxr_initialize_parameters), nullptr, runtimeRoot.c_str()};
    int code = init((directory / "StatsDirect.Headless.runtimeconfig.json").c_str(), &options, &context);
    if (code < 0 || !context) return;
    load_assembly_and_get_function_pointer_fn load = nullptr;
    code = get(context, hdt_load_assembly_and_get_function_pointer, (void**)&load);
    close(context);
    if (code < 0 || !load) return;
    const auto assembly = directory / "StatsDirect.Headless.dll";
    code = load(assembly.c_str(), "Exports, StatsDirect.Headless", "Paired", UNMANAGEDCALLERSONLY_METHOD, nullptr, (void**)&paired);
    if (code < 0) { paired = nullptr; return; }
    code = load(assembly.c_str(), "Exports, StatsDirect.Headless", "Report", UNMANAGEDCALLERSONLY_METHOD, nullptr, (void**)&report);
    if (code < 0) report = nullptr;
    code = load(assembly.c_str(), "Exports, StatsDirect.Headless", "PairedNamed", UNMANAGEDCALLERSONLY_METHOD, nullptr, (void**)&pairedNamed);
    if (code < 0) pairedNamed = nullptr;
    code = load(assembly.c_str(), "Exports, StatsDirect.Headless", "PairedOptions", UNMANAGEDCALLERSONLY_METHOD, nullptr, (void**)&pairedOptions);
    if (code < 0) pairedOptions = nullptr;
    code = load(assembly.c_str(), "WorkbookIO, StatsDirect.Headless", "Invoke", UNMANAGEDCALLERSONLY_METHOD, nullptr, (void**)&workbookRequest);
    if (code < 0) workbookRequest = nullptr;
    code = load(assembly.c_str(), "WorkbookIO, StatsDirect.Headless", "Free", UNMANAGEDCALLERSONLY_METHOD, nullptr, (void**)&workbookFree);
    if (code < 0) workbookFree = nullptr;
    code = load(assembly.c_str(), "WorkbookIO, StatsDirect.Headless", "InvokeCopied", UNMANAGEDCALLERSONLY_METHOD, nullptr, (void**)&workbookCopied);
    if (code < 0) workbookCopied = nullptr;
    code = load(assembly.c_str(), "AnalysisIO, StatsDirect.Headless", "Invoke", UNMANAGEDCALLERSONLY_METHOD, nullptr, (void**)&analysisRequest);
    if (code < 0) analysisRequest = nullptr;
    code = load(assembly.c_str(), "AnalysisIO, StatsDirect.Headless", "Free", UNMANAGEDCALLERSONLY_METHOD, nullptr, (void**)&analysisFree);
    if (code < 0) analysisFree = nullptr;
    code = load(assembly.c_str(), "OperationSessions, StatsDirect.Headless", "Invoke", UNMANAGEDCALLERSONLY_METHOD, nullptr, (void**)&operationRequest);
    if (code < 0) operationRequest = nullptr;
    code = load(assembly.c_str(), "OperationSessions, StatsDirect.Headless", "Free", UNMANAGEDCALLERSONLY_METHOD, nullptr, (void**)&operationFree);
    if (code < 0) operationFree = nullptr;
    code = load(assembly.c_str(), "CalculatorIO, StatsDirect.Headless", "Invoke", UNMANAGEDCALLERSONLY_METHOD, nullptr, (void**)&calculatorRequest);
    if (code < 0) calculatorRequest = nullptr;
    code = load(assembly.c_str(), "CalculatorIO, StatsDirect.Headless", "Free", UNMANAGEDCALLERSONLY_METHOD, nullptr, (void**)&calculatorFree);
    if (code < 0) calculatorFree = nullptr;
    code = load(assembly.c_str(), "RScriptIO, StatsDirect.Headless", "Invoke", UNMANAGEDCALLERSONLY_METHOD, nullptr, (void**)&rScriptRequest);
    if (code < 0) rScriptRequest = nullptr;
    code = load(assembly.c_str(), "RScriptIO, StatsDirect.Headless", "Free", UNMANAGEDCALLERSONLY_METHOD, nullptr, (void**)&rScriptFree);
    if (code < 0) rScriptFree = nullptr;
    code = load(assembly.c_str(), "MeasurementChecks, StatsDirect.Headless", "Invoke", UNMANAGEDCALLERSONLY_METHOD, nullptr, (void**)&measurementRequest);
    if (code < 0) measurementRequest = nullptr;
    code = load(assembly.c_str(), "MeasurementChecks, StatsDirect.Headless", "Free", UNMANAGEDCALLERSONLY_METHOD, nullptr, (void**)&measurementFree);
    if (code < 0) measurementFree = nullptr;
    code = load(assembly.c_str(), "FormulaIO, StatsDirect.Headless", "Invoke", UNMANAGEDCALLERSONLY_METHOD, nullptr, (void**)&formulaRequest);
    if (code < 0) formulaRequest = nullptr;
    code = load(assembly.c_str(), "FormulaIO, StatsDirect.Headless", "Free", UNMANAGEDCALLERSONLY_METHOD, nullptr, (void**)&formulaFree);
    if (code < 0) formulaFree = nullptr;
}
extern "C" int statsdirect_paired_t(const double* before, const double* after, int count, double confidence, double* output, int capacity) {
    std::call_once(initialized, initialize);
    return paired ? paired(before, after, count, confidence, output, capacity) : 5;
}
extern "C" int statsdirect_paired_report(char* buffer, int capacity) {
    std::call_once(initialized, initialize);
    return report ? report(buffer, capacity) : -1;
}

extern "C" int statsdirect_paired_t_named(const double* before, const double* after, int count, double confidence, double* output, int capacity, const char* first, const char* second) {
    std::call_once(initialized, initialize);
    return pairedNamed ? pairedNamed(before, after, count, confidence, output, capacity, first, second) : 5;
}
extern "C" char* statsdirect_workbook(const char* request) {
    std::call_once(initialized, initialize);
    return workbookRequest && workbookFree ? workbookRequest(request) : nullptr;
}
// Cells copied in Excel, from the bytes that Excel gives. The answer is freed as every other answer about a workbook.
extern "C" char* statsdirect_workbook_copied_cells(const void* copy, long length) {
    std::call_once(initialized, initialize);
    return workbookCopied && workbookFree ? workbookCopied(copy, length) : nullptr;
}
extern "C" void statsdirect_workbook_free(char* result) {
    if (workbookFree) workbookFree(result);
}

extern "C" char* statsdirect_analysis(const char* request) {
    std::call_once(initialized, initialize);
    return analysisRequest && analysisFree ? analysisRequest(request) : nullptr;
}
extern "C" void statsdirect_analysis_free(char* result) { if (analysisFree) analysisFree(result); }

extern "C" int statsdirect_paired_t_options(const double* before, const double* after, int count, double confidence, double* output, int capacity, const char* first, const char* second, int agreement) {
    std::call_once(initialized, initialize);
    return pairedOptions ? pairedOptions(before, after, count, confidence, output, capacity, first, second, agreement) : 5;
}

extern "C" char* statsdirect_operation(const char* request) {
    std::call_once(initialized, initialize);
    return operationRequest && operationFree ? operationRequest(request) : nullptr;
}
extern "C" void statsdirect_operation_free(char* result) { if (operationFree) operationFree(result); }

extern "C" char* statsdirect_calculator(const char* request) {
    std::call_once(initialized, initialize);
    return calculatorRequest && calculatorFree ? calculatorRequest(request) : nullptr;
}
extern "C" void statsdirect_calculator_free(char* result) { if (calculatorFree) calculatorFree(result); }

// The R script of a result, written by the engine from the record of its run (RScriptIO).
extern "C" char* statsdirect_r_script(const char* request) {
    std::call_once(initialized, initialize);
    return rScriptRequest && rScriptFree ? rScriptRequest(request) : nullptr;
}
extern "C" void statsdirect_r_script_free(char* result) { if (rScriptFree) rScriptFree(result); }

// The local check behind AI Assist's distribution cards: two selected columns' diagnostics and the card's lines (MeasurementChecks).
extern "C" char* statsdirect_measurement_check(const char* request) {
    std::call_once(initialized, initialize);
    return measurementRequest && measurementFree ? measurementRequest(request) : nullptr;
}
extern "C" void statsdirect_measurement_check_free(char* result) { if (measurementFree) measurementFree(result); }

// The formula engine: one request of the worksheet page to the session of the workbook it shows (FormulaIO).
extern "C" char* statsdirect_formula(const char* id, const char* request) {
    std::call_once(initialized, initialize);
    return formulaRequest && formulaFree ? formulaRequest(id, request) : nullptr;
}
extern "C" void statsdirect_formula_free(char* result) { if (formulaFree) formulaFree(result); }

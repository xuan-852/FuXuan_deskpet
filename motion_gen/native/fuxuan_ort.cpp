#include <onnxruntime_cxx_api.h>
#include <memory>

struct Model {
    Ort::Env env{ORT_LOGGING_LEVEL_WARNING, "FuXuan CFM"};
    Ort::SessionOptions options;
    std::unique_ptr<Ort::Session> session;

    Model(const void* bytes, size_t length) {
        options.SetIntraOpNumThreads(4);
        options.SetInterOpNumThreads(1);
        session = std::make_unique<Ort::Session>(env, bytes, length, options);
    }
};

extern "C" __declspec(dllexport) Model* FxMotionOpen(const void* bytes, int length) noexcept {
    try { return new Model(bytes, length); }
    catch (...) { return nullptr; }
}

extern "C" __declspec(dllexport) int FxMotionRun(Model* model, float* history,
        float* condition, float* noise, float* output) noexcept {
    try {
        const char* names[] = {"hist_raw", "cond", "noise"};
        const char* outputs[] = {"future_raw"};
        const int64_t hist_shape[] = {1, 8, 134}, cond_shape[] = {1, 12}, future_shape[] = {1, 16, 134};
        auto memory = Ort::MemoryInfo::CreateCpu(OrtArenaAllocator, OrtMemTypeDefault);
        Ort::Value inputs[] = {
            Ort::Value::CreateTensor<float>(memory, history, 8 * 134, hist_shape, 3),
            Ort::Value::CreateTensor<float>(memory, condition, 12, cond_shape, 2),
            Ort::Value::CreateTensor<float>(memory, noise, 16 * 134, future_shape, 3)
        };
        auto result = Ort::Value::CreateTensor<float>(memory, output, 16 * 134, future_shape, 3);
        model->session->Run(Ort::RunOptions{nullptr}, names, inputs, 3, outputs, &result, 1);
        return 1;
    } catch (...) { return 0; }
}

extern "C" __declspec(dllexport) void FxMotionClose(Model* model) noexcept { delete model; }

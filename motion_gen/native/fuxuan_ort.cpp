#include <onnxruntime_cxx_api.h>
#include <memory>
#include <stdexcept>
#include <string>
#include <vector>

struct Model {
    Ort::Env env{ORT_LOGGING_LEVEL_WARNING, "FuXuan CFM"};
    Ort::SessionOptions options;
    std::unique_ptr<Ort::Session> session;
    const int64_t condition_size;
    const bool stabilized;

    Model(const void* bytes, size_t length, int condition_size, bool stabilized)
        : condition_size(condition_size), stabilized(stabilized) {
        options.SetIntraOpNumThreads(4);
        options.SetInterOpNumThreads(1);
        session = std::make_unique<Ort::Session>(env, bytes, length, options);
        if (session->GetInputCount() != (stabilized ? 4 : 3) || session->GetOutputCount() != (stabilized ? 2 : 1))
            throw std::invalid_argument("Unexpected motion graph inputs or outputs");
        Ort::AllocatorWithDefaultOptions allocator;
        auto input = session->GetInputNameAllocated(1, allocator);
        auto output = session->GetOutputNameAllocated(0, allocator);
        auto input_type = session->GetInputTypeInfo(1);
        auto input_shape = input_type.GetTensorTypeAndShapeInfo().GetShape();
        if (std::string(input.get()) != "cond" || std::string(output.get()) != "future_raw" ||
            input_shape != std::vector<int64_t>{1, condition_size})
            throw std::invalid_argument("Motion condition or output does not match manifest");
        if (stabilized) {
            auto anchor = session->GetInputNameAllocated(3, allocator);
            auto presented = session->GetOutputNameAllocated(1, allocator);
            if (std::string(anchor.get()) != "previous_display" || std::string(presented.get()) != "stabilized_future")
                throw std::invalid_argument("Motion execution tensors do not match manifest");
        }
    }
};

extern "C" __declspec(dllexport) Model* FxMotionOpen(const void* bytes, int length) noexcept {
    try { return new Model(bytes, length, 12, false); }
    catch (...) { return nullptr; }
}

extern "C" __declspec(dllexport) Model* FxMotionOpenStabilizedV2(const void* bytes, int length) noexcept {
    try { return new Model(bytes, length, 18, true); }
    catch (...) { return nullptr; }
}

static int Run(Model* model, float* history, float* condition, float* noise, float* raw,
        float* previous_display, float* presented) noexcept {
    try {
        const char* names[] = {"hist_raw", "cond", "noise", "previous_display"};
        const char* outputs[] = {"future_raw", "stabilized_future"};
        const int64_t hist_shape[] = {1, 8, 134}, cond_shape[] = {1, model->condition_size};
        const int64_t future_shape[] = {1, 16, 134}, anchor_shape[] = {1, 1, 134};
        auto memory = Ort::MemoryInfo::CreateCpu(OrtArenaAllocator, OrtMemTypeDefault);
        Ort::Value inputs[] = {
            Ort::Value::CreateTensor<float>(memory, history, 8 * 134, hist_shape, 3),
            Ort::Value::CreateTensor<float>(memory, condition, model->condition_size, cond_shape, 2),
            Ort::Value::CreateTensor<float>(memory, noise, 16 * 134, future_shape, 3),
            Ort::Value(nullptr)
        };
        Ort::Value result[] = { Ort::Value::CreateTensor<float>(memory, raw, 16 * 134, future_shape, 3),
                                Ort::Value(nullptr) };
        if (model->stabilized) {
            inputs[3] = Ort::Value::CreateTensor<float>(memory, previous_display, 134, anchor_shape, 3);
            result[1] = Ort::Value::CreateTensor<float>(memory, presented, 16 * 134, future_shape, 3);
        }
        model->session->Run(Ort::RunOptions{nullptr}, names, inputs, model->stabilized ? 4 : 3,
                            outputs, result, model->stabilized ? 2 : 1);
        return 1;
    } catch (...) { return 0; }
}

extern "C" __declspec(dllexport) int FxMotionRun(Model* model, float* history, float* condition,
        float* noise, float* output) noexcept {
    if (!model || model->stabilized) return 0;
    return Run(model, history, condition, noise, output, nullptr, nullptr);
}

extern "C" __declspec(dllexport) int FxMotionRunStabilizedV2(Model* model, float* history, float* condition,
        float* noise, float* previous_display, float* raw, float* presented) noexcept {
    if (!model || !model->stabilized) return 0;
    return Run(model, history, condition, noise, raw, previous_display, presented);
}

extern "C" __declspec(dllexport) void FxMotionClose(Model* model) noexcept { delete model; }

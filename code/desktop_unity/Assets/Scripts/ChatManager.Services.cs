using UnityEngine;

// The standalone chat host still works without a desktop assembly. Once bound,
// never resolve a missing dependency from a different resident or scene.
public partial class ChatManager
{
    private bool _installed;
    private HybridRenderer _installedRenderer;
    private ChatBubble _installedBubble;
    private PetMemory _conversationMemory;
    private PersonalityManager _conversationPersonality;
    private PreferencesManager _conversationPreferences;
    private KnowledgeBaseManager _conversationKnowledge;
    private MotionMemoryManager _conversationMotionMemory;
    private TaskTemplateManager _conversationTemplates;
    private LocalLLMAgentService _conversationModel;
    private MotionAgent _conversationMotion;

    internal void BindInstalledServices(FxInputs inputs)
    {
        activityTracker = inputs.Read(FxUnity.Port<ActivityTracker>());
        _installedRenderer = inputs.Read(FxUnity.Port<HybridRenderer>());
        _installedBubble = inputs.Read(FxUnity.Port<ChatBubble>());
        _conversationMemory = inputs.Read(FxUnity.Port<PetMemory>());
        _conversationPersonality = inputs.Read(FxUnity.Port<PersonalityManager>());
        _conversationPreferences = inputs.Read(FxUnity.Port<PreferencesManager>());
        _conversationKnowledge = inputs.Read(FxUnity.Port<KnowledgeBaseManager>());
        _conversationMotionMemory = inputs.Read(FxUnity.Port<MotionMemoryManager>());
        _conversationTemplates = inputs.Read(FxUnity.Port<TaskTemplateManager>());
        _conversationModel = inputs.Read(FxUnity.Port<LocalLLMAgentService>());
        _conversationMotion = inputs.Read(FxUnity.Port<MotionAgent>());
        _installed = true;
    }

    private HybridRenderer ConversationRenderer => _installed ? _installedRenderer : FindObjectOfType<HybridRenderer>();
    private ChatBubble ConversationBubble => _installed ? _installedBubble : FindObjectOfType<ChatBubble>();
    private Live2DRenderer ConversationLive => !_installed ? FindObjectOfType<Live2DRenderer>() :
        _installedRenderer != null ? _installedRenderer.live2DRenderer : null;
    internal Model3DRenderer ConversationActor => !_installed ? FindObjectOfType<Model3DRenderer>() :
        _installedRenderer != null ? _installedRenderer.model3DRenderer : null;
    private PetMemory ConversationMemory => _installed ? _conversationMemory : PetMemory.Instance;
    private PersonalityManager ConversationPersonality => _installed ? _conversationPersonality : PersonalityManager.Instance;
    private PreferencesManager ConversationPreferences => _installed ? _conversationPreferences : PreferencesManager.Instance;
    private KnowledgeBaseManager ConversationKnowledge => _installed ? _conversationKnowledge : KnowledgeBaseManager.Instance;
    private MotionMemoryManager ConversationMotionMemory => _installed ? _conversationMotionMemory : MotionMemoryManager.Instance;
    private TaskTemplateManager ConversationTemplates => _installed ? _conversationTemplates : TaskTemplateManager.Instance;
    private LocalLLMAgentService ConversationModel => _installed ? _conversationModel : LocalLLMAgentService.Instance;
    private MotionAgent ConversationMotion => _installed ? _conversationMotion : MotionAgent.Instance;
}

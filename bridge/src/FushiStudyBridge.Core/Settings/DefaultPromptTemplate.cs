namespace FushiStudyBridge.Core;

/// <summary>
/// 默认的中文日语精读提示词。占位符：{{title}} {{cue}} {{context}} {{position}}。
/// 当没有上下文时 {{context}} 为空，PromptBuilder 会清理掉多余空行，模板读起来仍然自然。
/// </summary>
public static class DefaultPromptTemplate
{
    public const string Text =
@"你是一位细致、耐心的日语精读老师。请结合字幕语境，带我吃透下面这句日语。

作品：{{title}}
播放位置：{{position}}

{{context}}
【当前句】
{{cue}}

请用中文按以下结构讲解：
1. 自然翻译：给出贴合当前语境的自然中文翻译，不要生硬直译。
2. 语法拆解：说明句子结构、词形变化、助词与省略成分。
3. 重点词汇与表达：挑出值得记的单词和固定搭配，标注读音与含义。
4. 易错点与语感：指出容易误解的地方、语气强弱与使用场景。
5. 同类例句：给 2～3 个语感相近的日语例句，并附中文翻译。

如果上面提供了前文或后文，只把它们当作理解当前句的线索，讲解重点始终放在【当前句】上。";
}

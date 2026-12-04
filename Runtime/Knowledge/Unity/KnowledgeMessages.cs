namespace MToolKit.Knowledge.Unity
{
    public enum KnowledgeCatalogChange
    {
        Initialized,
        ProviderInvalidated,
        LocaleChanged
    }

    public readonly struct KnowledgeCatalogChangedMessage
    {
        public KnowledgeCatalogChange Change { get; }

        public KnowledgeCatalogChangedMessage(KnowledgeCatalogChange change) => Change = change;
    }

    public readonly struct KnowledgeProgressChangedMessage
    {
        public KnowledgeChange Change { get; }

        public KnowledgeProgressChangedMessage(KnowledgeChange change) => Change = change;
    }
}

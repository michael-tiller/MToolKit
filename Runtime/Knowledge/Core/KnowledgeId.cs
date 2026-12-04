using System;
using System.Linq;

namespace MToolKit.Knowledge
{
    public readonly struct KnowledgeId : IEquatable<KnowledgeId>, IComparable<KnowledgeId>
    {
        public KnowledgeId(string value)
        {
            if (string.IsNullOrEmpty(value) || !value.Split('.').All(KnowledgeSyntax.IsToken))
                throw new ArgumentException("Expected a dot-separated knowledge identifier.", nameof(value));

            Value = value;
        }

        public string Value { get; }

        public int CompareTo(KnowledgeId other) => StringComparer.Ordinal.Compare(Value, other.Value);
        public bool Equals(KnowledgeId other) => StringComparer.Ordinal.Equals(Value, other.Value);
        public override bool Equals(object obj) => obj is KnowledgeId other && Equals(other);
        public override int GetHashCode() => Value == null ? 0 : StringComparer.Ordinal.GetHashCode(Value);
        public override string ToString() => Value ?? string.Empty;

        public static bool operator ==(KnowledgeId left, KnowledgeId right) => left.Equals(right);
        public static bool operator !=(KnowledgeId left, KnowledgeId right) => !left.Equals(right);

        internal void RequireValue(string parameter)
        {
            if (Value == null)
                throw new ArgumentException("A knowledge identifier is required.", parameter);
        }
    }

    internal static class KnowledgeSyntax
    {
        public static bool IsToken(string value)
        {
            return !string.IsNullOrEmpty(value)
                && IsLowercaseOrDigit(value[0])
                && IsLowercaseOrDigit(value[value.Length - 1])
                && value.All(character => IsLowercaseOrDigit(character) || character == '-');
        }

        public static bool IsCategory(string value)
        {
            return !string.IsNullOrEmpty(value) && value.Split('/').All(IsToken);
        }

        public static bool IsLocale(string value)
        {
            if (string.IsNullOrEmpty(value))
                return false;

            var parts = value.Split('-');
            return parts[0].Length >= 2 && parts[0].Length <= 8 && parts[0].All(IsAsciiLetter)
                && parts.Skip(1).All(part => part.Length >= 1 && part.Length <= 8
                    && part.All(IsAsciiLetterOrDigit));
        }

        public static bool IsResource(string value)
        {
            return !string.IsNullOrEmpty(value)
                && value.Split('/').All(part => part.Length > 0 && IsAsciiLetterOrDigit(part[0])
                    && part.All(character => IsAsciiLetterOrDigit(character)
                        || character == '.' || character == '_' || character == '-'));
        }

        public static void RequireToken(string value, string parameter)
        {
            if (!IsToken(value))
                throw new ArgumentException("Expected a lowercase knowledge token.", parameter);
        }

        private static bool IsLowercaseOrDigit(char value) =>
            (value >= 'a' && value <= 'z') || (value >= '0' && value <= '9');

        private static bool IsAsciiLetter(char value) =>
            (value >= 'a' && value <= 'z') || (value >= 'A' && value <= 'Z');

        private static bool IsAsciiLetterOrDigit(char value) =>
            IsAsciiLetter(value) || (value >= '0' && value <= '9');
    }
}

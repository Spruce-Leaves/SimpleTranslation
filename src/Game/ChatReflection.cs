using System;
using System.Reflection;

namespace SimpleTranslation
{
    /// <summary>
    /// ChatMessage and ChatMessageEventArgs are internal game types, so they
    /// cannot be referenced from a plugin assembly. Access their public
    /// properties through reflection instead.
    /// </summary>
    internal static class ChatReflection
    {
        private const BindingFlags Flags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        // Assembly.GetType per loaded assembly instead of AccessTools.TypeByName:
        // the first TypeByName call builds a cache over every type of every
        // assembly (~12s on this game) and is shared with other plugins such as
        // the WarThunder stats page, which is why whichever page is opened first
        // froze and the other did not.
        private static readonly Type ChatMessageType = FindType("ChatMessage");
        private static readonly Type ChatMessageEventArgsType = FindType("ChatMessageEventArgs");

        static ChatReflection()
        {
            SimpleTranslationPlugin.Log?.LogInfo(
                "SimpleTranslation: chat reflection ready (ChatMessage="
                + (ChatMessageType != null) + ", eventArgs=" + (ChatMessageEventArgsType != null) + ")");
        }

        private static readonly PropertyInfo MessageTextProperty =
            ChatMessageType?.GetProperty("MessageText", Flags);

        private static readonly PropertyInfo PlayerNameProperty =
            ChatMessageType?.GetProperty("PlayerName", Flags);

        private static readonly PropertyInfo EventArgsMessageProperty =
            ChatMessageEventArgsType?.GetProperty("Message", Flags);

        /// <summary>
        /// Assembly.GetType only matches the full name, but ChatMessage lives in
        /// a game namespace (and is internal), so fall back to a short-name
        /// scan, Game.dll first. AccessTools.TypeByName did that too, at the
        /// price of building its all-assembly type cache (~12s on this game).
        /// </summary>
        private static Type FindType(string name)
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();

            // Fast path: the caller may already pass a full name.
            for (var i = 0; i < assemblies.Length; i++)
            {
                var assembly = assemblies[i];
                if (assembly == null)
                {
                    continue;
                }

                try
                {
                    var type = assembly.GetType(name, false, false);
                    if (type != null)
                    {
                        return type;
                    }
                }
                catch
                {
                    // Dynamic/reflection-only assemblies may throw.
                }
            }

            // Short-name scan. ChatMessage is defined in Game.dll, so look
            // there first and only then sweep the other assemblies.
            Assembly game = null;
            for (var i = 0; i < assemblies.Length; i++)
            {
                var assembly = assemblies[i];
                if (assembly == null)
                {
                    continue;
                }

                try
                {
                    if (string.Equals(
                            assembly.GetName().Name, "Game", StringComparison.OrdinalIgnoreCase))
                    {
                        game = assembly;
                        break;
                    }
                }
                catch
                {
                    // ignored
                }
            }

            if (game != null)
            {
                var gameType = FindShortName(game, name);
                if (gameType != null)
                {
                    return gameType;
                }
            }

            for (var i = 0; i < assemblies.Length; i++)
            {
                var assembly = assemblies[i];
                if (assembly == null || ReferenceEquals(assembly, game))
                {
                    continue;
                }

                var type = FindShortName(assembly, name);
                if (type != null)
                {
                    return type;
                }
            }

            return null;
        }

        private static Type FindShortName(Assembly assembly, string name)
        {
            try
            {
                var types = assembly.GetTypes();
                for (var i = 0; i < types.Length; i++)
                {
                    var type = types[i];
                    if (type != null &&
                        string.Equals(type.Name, name, StringComparison.Ordinal))
                    {
                        return type;
                    }
                }
            }
            catch
            {
                // ReflectionTypeLoadException and friends.
            }

            return null;
        }

        public static string GetMessageText(object message)
        {
            if (message == null)
            {
                return null;
            }

            try
            {
                return MessageTextProperty?.GetValue(message) as string;
            }
            catch
            {
                return null;
            }
        }

        public static string GetPlayerName(object message)
        {
            if (message == null)
            {
                return null;
            }

            try
            {
                return PlayerNameProperty?.GetValue(message) as string;
            }
            catch
            {
                return null;
            }
        }

        public static object GetEventArgsMessage(object eventArgs)
        {
            if (eventArgs == null)
            {
                return null;
            }

            try
            {
                return EventArgsMessageProperty?.GetValue(eventArgs);
            }
            catch
            {
                return null;
            }
        }
    }
}

using System;
using System.Reflection;
using HarmonyLib;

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

        private static readonly Type ChatMessageType = AccessTools.TypeByName("ChatMessage");
        private static readonly Type ChatMessageEventArgsType = AccessTools.TypeByName("ChatMessageEventArgs");

        private static readonly PropertyInfo MessageTextProperty =
            ChatMessageType?.GetProperty("MessageText", Flags);

        private static readonly PropertyInfo PlayerNameProperty =
            ChatMessageType?.GetProperty("PlayerName", Flags);

        private static readonly PropertyInfo EventArgsMessageProperty =
            ChatMessageEventArgsType?.GetProperty("Message", Flags);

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

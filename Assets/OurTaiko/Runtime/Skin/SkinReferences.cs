using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// Finds where a scene keeps the game's pictures and puts the pack's in their place (Skin.Resolve):
    /// what Unity's own components draw (Image, RawImage, SpriteRenderer, SpriteMask), and the fields
    /// of the game's components that the scene file fills: sprites and textures, lists of them, the
    /// game's serializable classes and structs that hold them, and its art sets (copied, Skin.Bound).
    /// Only the game's types are looked into (assemblies named OurTaiko…), and only fields Unity
    /// serializes: what a component works out for itself it works out from fields already changed.
    /// </summary>
    public static class SkinReferences
    {
        enum Kind { Sprite, Texture, ArtSet, Nested }

        readonly struct Slot
        {
            public readonly FieldInfo Field;
            public readonly Kind Kind;
            /// <summary>An array or a List of the kind.</summary>
            public readonly bool Many;
            public Slot(FieldInfo field, Kind kind, bool many) { Field = field; Kind = kind; Many = many; }
        }

        /// <summary>Serializable classes may hold themselves; nothing the game has is this deep.</summary>
        const int MaximumDepth = 8;

        static readonly Dictionary<Type, Slot[]> plans = new Dictionary<Type, Slot[]>();
        static readonly Dictionary<Type, bool> draws = new Dictionary<Type, bool>();
        static readonly List<Component> components = new List<Component>();

        /// <summary>Puts the pack's pictures in every component under `root`, inactive ones too.</summary>
        public static void Bind(GameObject root)
        {
            root.GetComponentsInChildren(true, components);
            // A copy: binding an art set may run code that lists components itself.
            var found = components.ToArray();
            components.Clear();
            foreach (var component in found)
            {
                // A script that is missing.
                if (component == null) continue;
                switch (component)
                {
                    case Image image:
                        var sprite = Skin.Resolve(image.sprite);
                        if (!ReferenceEquals(sprite, image.sprite)) image.sprite = sprite;
                        break;
                    case RawImage raw:
                        var texture = Skin.Resolve(raw.texture);
                        if (!ReferenceEquals(texture, raw.texture)) raw.texture = texture;
                        break;
                    case SpriteRenderer renderer:
                        var drawn = Skin.Resolve(renderer.sprite);
                        if (!ReferenceEquals(drawn, renderer.sprite)) renderer.sprite = drawn;
                        break;
                    case SpriteMask mask:
                        var shape = Skin.Resolve(mask.sprite);
                        if (!ReferenceEquals(shape, mask.sprite)) mask.sprite = shape;
                        break;
                }
                if (component is MonoBehaviour && Ours(component.GetType())) BindFields(component);
            }
        }

        /// <summary>Puts the pack's pictures in the serialized fields of one of the game's objects.</summary>
        public static void BindFields(object target) => BindFields(target, 0);

        /// <summary>Whether objects of the type hold pictures in their serialized fields, themselves or through what they hold.</summary>
        public static bool Draws(Type type)
        {
            if (draws.TryGetValue(type, out bool known)) return known;
            // False while it is being worked out: a type that only leads back to itself draws nothing.
            draws[type] = false;
            bool any = false;
            foreach (var slot in Plan(type))
            {
                if (slot.Kind == Kind.Sprite || slot.Kind == Kind.Texture) any = true;
                else if (Draws(slot.Many ? Element(slot.Field.FieldType) : slot.Field.FieldType)) any = true;
                if (any) break;
            }
            return draws[type] = any;
        }

        static void BindFields(object target, int depth)
        {
            if (target == null || depth > MaximumDepth) return;
            foreach (var slot in Plan(target.GetType()))
            {
                object value = slot.Field.GetValue(target);
                if (value == null) continue;
                if (!slot.Many)
                {
                    object next = One(slot.Kind, value, depth);
                    if (!ReferenceEquals(next, value) || slot.Field.FieldType.IsValueType) slot.Field.SetValue(target, next);
                    continue;
                }
                var list = (IList)value;
                bool structs = Element(slot.Field.FieldType).IsValueType;
                for (int i = 0; i < list.Count; i++)
                {
                    object item = list[i];
                    if (item == null) continue;
                    object next = One(slot.Kind, item, depth);
                    if (!ReferenceEquals(next, item) || structs) list[i] = next;
                }
            }
        }

        static object One(Kind kind, object value, int depth)
        {
            switch (kind)
            {
                case Kind.Sprite: return Skin.Resolve((Sprite)value);
                case Kind.Texture: return Skin.Resolve((Texture)value);
                case Kind.ArtSet: return Skin.Bound((ScriptableObject)value);
                default:
                    // A struct arrives boxed: its fields are set in the box, which the caller stores back.
                    BindFields(value, depth + 1);
                    return value;
            }
        }

        /// <summary>The fields of the type, and of the game's types it derives from, that may hold pictures.</summary>
        static Slot[] Plan(Type type)
        {
            if (plans.TryGetValue(type, out var plan)) return plan;
            var slots = new List<Slot>();
            for (var level = type; level != null && Ours(level); level = level.BaseType)
                foreach (var field in level.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (field.IsInitOnly || field.IsLiteral || field.IsNotSerialized) continue;
                    if (!field.IsPublic && field.GetCustomAttribute<SerializeField>() == null) continue;
                    var fieldType = field.FieldType;
                    var element = Element(fieldType);
                    if (KindOf(element ?? fieldType) is Kind kind) slots.Add(new Slot(field, kind, element != null));
                }
            return plans[type] = slots.ToArray();
        }

        /// <summary>What an array or a List holds; null for any other type.</summary>
        static Type Element(Type type)
        {
            if (type.IsArray) return type.GetArrayRank() == 1 ? type.GetElementType() : null;
            return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>) ? type.GetGenericArguments()[0] : null;
        }

        static Kind? KindOf(Type type)
        {
            if (type == typeof(Sprite)) return Kind.Sprite;
            if (type == typeof(Texture2D) || type == typeof(Texture)) return Kind.Texture;
            if (typeof(ScriptableObject).IsAssignableFrom(type)) return Ours(type) ? Kind.ArtSet : (Kind?)null;
            // Components, prefabs and other assets are not followed: what is in the scene is found there.
            if (typeof(UnityEngine.Object).IsAssignableFrom(type)) return null;
            if (type.IsPrimitive || type.IsEnum || type == typeof(string)) return null;
            return Ours(type) && type.IsSerializable ? Kind.Nested : (Kind?)null;
        }

        static bool Ours(Type type) => type.Assembly.GetName().Name.StartsWith("OurTaiko", StringComparison.Ordinal);
    }
}

# Tinyhand

![NuGet](https://img.shields.io/nuget/v/Tinyhand) ![Build and Test](https://github.com/archi-Doc/Tinyhand/workflows/Build%20and%20Test/badge.svg)

Tinyhand is a fast, low-allocation serializer for C#. A source generator writes the serialization code at compile time, so no code is generated at run time and NativeAOT is supported.

- **Binary format**: compact data based on MessagePack, for storage and networking.
- **Text format**: readable data with comments, for settings files and logs.
- **Types**: classes, structs, records, generic types, unions, and most .NET collections. Private, readonly, init-only, and required members are supported.
- **Other features**: versioning, callbacks, locks, deep cloning, LZ4 compression, limits for untrusted data, change journals, and localized strings.

Tinyhand is based on [MessagePack for C#](https://github.com/neuecc/MessagePack-CSharp). [Japanese documentation](doc/README.jp.md) is also available.

## Contents

- [Installation](#installation)
- [Quick start](#quick-start)
- [Basic rules](#basic-rules)
- [Choosing an API](#choosing-an-api)
- [Defining types](#defining-types): [keys and members](#keys-and-members), [versioning](#versioning), [type options](#type-options), [member attributes](#member-attributes), [default values and null](#default-values-and-null), [reading into existing objects](#reading-into-existing-objects), [constructors](#constructors), [generated properties and length limits](#generated-properties-and-length-limits), [unions](#unions), [callbacks and locks](#callbacks-and-locks), [cloning and read-only wrappers](#cloning-and-read-only-wrappers), [exclude mode and signatures](#exclude-mode-and-signatures)
- [Serializer options](#serializer-options)
- [Text format](#text-format)
- [Streams, buffers, and compression](#streams-buffers-and-compression)
- [Supported types](#supported-types)
- [Untrusted data](#untrusted-data)
- [Custom serialization](#custom-serialization)
- [NativeAOT and type registration](#nativeaot-and-type-registration)
- [Other features](#other-features)
- [Cautions](#cautions)
- [Troubleshooting](#troubleshooting)
- [Repository](#repository)

## Installation

Tinyhand requires .NET 11 and C# 14 or later: use the .NET 11 SDK, or Visual Studio 2026 version 18.12 or later.

```sh
dotnet add package Tinyhand
```

The package contains the library and the source generator. No initialization code is needed.

## Quick start

Add `[TinyhandObject]` to a `partial` type, give each member a `[Key]`, and call `TinyhandSerializer`.

```csharp
using Tinyhand;

var person = new Person { Id = 1, Name = "Ada", Tags = ["math", "code"] };

byte[] bytes = TinyhandSerializer.Serialize(person);
Person? copy = TinyhandSerializer.Deserialize<Person>(bytes);

[TinyhandObject]
public partial class Person
{
    [Key(0)]
    public int Id { get; set; }

    [Key(1)]
    public string Name { get; set; } = string.Empty;

    [Key(2)]
    public List<string> Tags { get; set; } = [];

    [IgnoreMember]
    public bool IsSelected { get; set; } // Not serialized.
}
```

For text, use the member names as keys. These three options are recommended for settings files:

```csharp
using Tinyhand;

var settings = new ServerSettings { Host = "example.com" };

string text = TinyhandSerializer.SerializeToString(settings);
ServerSettings? loaded = TinyhandSerializer.DeserializeFromString<ServerSettings>(text);

[TinyhandObject(ImplicitMemberNameAsKey = true, SkipDefaultValues = false, EnumAsString = true)]
public partial class ServerSettings
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 8080;
    public LogLevel Level { get; set; } = LogLevel.Information;
    public List<string> Users { get; set; } = ["admin", "guest"];
}

public enum LogLevel { Debug, Information, Error }
```

The value of `text`:

```
Host="example.com"
Port=8080
Level=Information
Users=
  "admin", "guest"
```

## Basic rules

1. Add `[TinyhandObject]` to every type to serialize, including derived types and member types. The type and the types that contain it must be `partial`.
2. Give every settable public field and property a `[Key]`, or exclude it with `[IgnoreMember]`. Otherwise, the build fails with error TG007.
3. Do not mix integer keys and string keys in one type. Do not change or reuse a key after data has been saved.
4. Give every non-nullable reference member an initializer, such as `= string.Empty`, `= []`, or `= new()`.
5. Read data with the same options that were used to write it.
6. `Deserialize<T>` returns null if the data is nil. It throws `TinyhandException` if the data is invalid.
7. Use `TinyhandSecurity.UntrustedData` to read [untrusted data](#untrusted-data).

See [Cautions](#cautions) for behavior that is easy to miss.

## Choosing an API

These are static methods of `TinyhandSerializer`:

| Task | API |
| --- | --- |
| Write and read bytes | `Serialize(value)`, `Deserialize<T>(bytes)` |
| Read bytes without exceptions | `TryDeserialize<T>(bytes, out value)`; false means an error or null |
| Reject extra bytes after the value | `DeserializeExact<T>(bytes)`, `TryDeserializeExact<T>(bytes, out value)` |
| Read several values from one buffer | `Deserialize<T>(bytes, out bytesRead, options)` |
| Write to your own buffer | `Serialize(bufferWriter, value)` |
| Write to pooled memory | `SerializeToRentMemory(value)`; call `Return()` after use |
| Write to and read from a stream | `Serialize(stream, value)`, `Deserialize<T>(stream)`, `SerializeAsync`, `DeserializeAsync` |
| Write and read text | `SerializeToString(value)`, `DeserializeFromString<T>(text)` |
| Write and read UTF-8 text | `SerializeToUtf8(value)`, `DeserializeFromUtf8<T>(utf8)` |
| Read text without exceptions | `DeserializeFromStringOrDefault<T>(text)` |
| Read into an existing object | `DeserializeObject(bytes, ref value)` |
| Create an object with its default values | `Reconstruct<T>()` |
| Make a deep copy | `Clone(value)` |
| Get a 64-bit hash of the data | `GetXxHash3(value)` |
| Write data to be signed or hashed | `SerializeSignature(value, level)` |
| Check whether a type can be serialized | `IsRegistered<T>()` |

- Namespaces: `Tinyhand` (serializer, options, attributes), `Tinyhand.IO` (`TinyhandReader`, `TinyhandWriter`, `JournalHelper`), `Tinyhand.Tree` (syntax trees), `Tinyhand.Resolvers` (`GeneratedResolver`), and `Arc.IO` (`ByteSequence`, a buffer writer with pooled memory).
- Most methods accept [options](#serializer-options) as the last argument. The XML documentation comments describe each overload, its exceptions, and who owns the memory.
- `Serialize`, `Deserialize`, and the text methods wrap errors in `TinyhandException`; `InnerException` has the cause. These exceptions are not wrapped: `OperationCanceledException` after you cancel the `CancellationToken` of a method that reads a stream, `ArgumentNullException` for a null stream, and some exceptions of your own `IBufferWriter<byte>`.
- `SerializeObject`, `DeserializeObject`, `ReconstructObject`, and `CloneObject` call the generated code of a `[TinyhandObject]` type directly, without looking up a formatter. The data format is the same. `SerializeObject(value)` never compresses the data, and the `DeserializeObject` methods cannot read LZ4 data.

## Defining types

### Keys and members

| | Integer keys: `[Key(0)]` | String keys: `[Key("name")]` |
| --- | --- | --- |
| Binary data | Array; the key is the position | Map of names and values |
| Text | `1, "Ada"` | `Id=1`, `Name="Ada"` |
| Use for | Small and fast data | Text, and data that people edit |

- Integer keys are 0 to 5000. Start at 0 and avoid gaps, because every unused number takes one byte.
- `[MemberNameAsKey]` uses the name of the member as its string key. `ImplicitMemberNameAsKey = true` does this for all members without a key.
- `AddAlternateKey = true` combines both kinds: integer keys for binary data, and names for text.

The accessibility decides which members need a key:

| Member | Without a key |
| --- | --- |
| Public field, or public property with a setter of any accessibility (also `init`) | Error TG007 |
| Private, protected, or internal member | Not serialized; add `[Key]` or set `IncludePrivateMembers = true` |
| Readonly field | Not serialized; `[Key]` includes it and needs `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>` |
| Property without a setter | Not serialized; `[Key]` causes error TG004 |
| Static member | Never serialized |

Inherited members follow the same rules, also if the base type has no `[TinyhandObject]`. Keys must be unique in the whole inheritance chain.

Records work in the same way. Use `property:` to give a parameter a key:

```csharp
[TinyhandObject(ImplicitMemberNameAsKey = true)]
public partial record Point(int X, int Y);

[TinyhandObject]
public partial record Size([property: Key(0)] int Width, [property: Key(1)] int Height);
```

### Versioning

Readers skip unknown keys, and missing members keep their default values. Old and new versions of a type can therefore read each other's data if you follow these rules:

- Add new members with new keys. For integer keys, use the next number. A new member with a string key and a [union](#unions) type must be nullable.
- Do not change the key or the type of an existing member. To rename a member with a string key, keep the old key: `[Key("OldName")]`.
- Do not change the initializer of an existing member. Values that are equal to the initializer are written as nil, so they would be read as the new initializer. Data that was written with `SkipDefaultValues = false` does not have this problem.
- Do not reuse the key of a removed member.
- To replace a member, keep the old one as a private field with its key, and copy its value in a `[TinyhandOnDeserialized]` method.
- Set `ReservedKeyCount = n` on a base type to reserve the keys 0 to n - 1 for its own members. Derived types that use them cause error TG039.

### Type options

Use these properties in `[TinyhandObject(...)]`. They apply to this type, but not to the types of its members.

| Property | Default | Effect |
| --- | --- | --- |
| `ImplicitMemberNameAsKey` | `false` | Uses member names as string keys for members without a key. |
| `ExplicitKeysOnly` | `false` | Serializes only members with a key. Applies to the members that this type declares, not to inherited ones. |
| `IncludePrivateMembers` | `false` | Also selects private, protected, and internal members. |
| `SkipDefaultValues` | `true` | Writes members that are equal to their initializer as nil. See [Default values and null](#default-values-and-null). |
| `EnumAsString` | `false` | Writes and reads enum members, `enum[]`, and `List<enum>` by name, in binary data and in text. Other collections, such as dictionaries, use numbers. |
| `AddAlternateKey` | `false` | Uses string keys for the text of a type with integer keys. `Key.AlternateKey` changes the name. |
| `ReuseMembers` | `true` | Reads into the existing instances of members instead of creating new ones. |
| `ReconstructMembers` | `true` | Lets `Reconstruct<T>()` create the null members of a struct. |
| `ReservedKeyCount` | `0` | Reserves integer keys for this type. |
| `LockMemberName` | `""` | Names the lock that is held while the object is read or written. |
| `UseServiceProvider` | `false` | Gets new instances from `TinyhandSerializer.ServiceProvider`. |
| `AddImmutable` | `false` | Generates a read-only wrapper class. |
| `AddSignatureId` | `true` | Writes a type identifier in signature mode. |
| `Structural` | `false` | Generates support for object trees and change journals. |
| `UseResolver` | `false` | Uses a registered formatter for members of this type. |
| `External` | `false` | Declares that another source generator implements this type. |

### Member attributes

| Attribute | Effect |
| --- | --- |
| `[Key(0)]`, `[Key("name")]` | Serializes the member. Properties: `PropertyName`, `PropertyAccessibility`, `AlternateKey`, `Exclude`, `Level`, and `IgnoreKeyReservation`. |
| `[MemberNameAsKey]` | Serializes the member with its name as the string key. |
| `[IgnoreMember]` | Excludes the member from serialization and cloning. |
| `[MaxLength(10)]`, `[MaxLength(10, 20)]` | Limits the length of a string, an array, or a list, and the length of its elements. |
| `[Reuse(false)]` | Reads the data of this member into a new instance instead of the existing one. Nil keeps the existing one. Overrides `ReuseMembers`. |
| `[Reconstruct(true)]` | Creates a nullable member if its string key is missing in the data. Overrides `ReconstructMembers`. Has no effect on `string?`, and on arrays and lists of `string` or a primitive type, such as `string[]?` and `List<int>?`. |

### Default values and null

Use field and property initializers for default values.

- **Writing**: a member that is equal to its constant initializer is written as nil (`null` in text). Constant initializers are numbers, characters, non-empty strings, enum values, `[]` for arrays, and `null` for strings. Structs always write all members. Set `SkipDefaultValues = false` to always write the values.
- **Reading**: nil members keep the value that the constructor or the initializer has set. Missing members do the same, with two exceptions for string keys. These also apply to the text of a type with `AddAlternateKey = true`.
  - A missing member with a constant initializer (except `[]`) is reset to it after reading. Do not set such a member in a constructor or in the setter of another member. The members of a missing struct are reset in the same way, unless the struct is nullable.
  - A missing non-nullable member of a `[TinyhandObject]` type is replaced by a new object if it is not reused, because of `[Reuse(false)]` or `ReuseMembers = false`. The values of an initializer such as `new() { Value = 9 }` are then lost.
- **Null**: for the same reason, a null member with a non-null initializer is read back as the initializer value. If null has a meaning, declare the member without an initializer.
- **Missing non-nullable members**: with string keys, a missing non-nullable reference member that is still null becomes an empty string, an empty collection, or a new object. There are two exceptions: a string with the initializer `= null!` stays null, and a [union](#unions) member causes a `TinyhandException`. With integer keys, a missing member that is null always stays null, so always use initializers.
- **Structs**: the constructor and the initializers of a struct are not executed when it is read. With string keys, missing members still get their constant initializers.

A type can implement `ITinyhandDefault` to decide when its values are written as nil.

### Reading into existing objects

`DeserializeObject` can read data into an existing object. Unserialized members, such as caches, are kept.

```csharp
Person? existing = new Person { IsSelected = true };
TinyhandSerializer.DeserializeObject(bytes, ref existing);
```

- Members of a `[TinyhandObject]` type are read in place too, unless `ReuseMembers` or `[Reuse(false)]` disables it. Dictionaries and sets are cleared and filled again. Arrays, lists, and other collections are replaced by new instances.
- Nil keeps the **current** value. Default values are written as nil, so set `SkipDefaultValues = false` for types that are read in place. A null value never replaces the current value.
- Missing members also keep their current values, with the exceptions for string keys that are described in [Default values and null](#default-values-and-null).
- Nil also keeps the values of an initializer such as `public Child Child { get; set; } = new() { Value = 9 };`. For example, if `Child` declares `Value` with the initializer `= 1`, the value 1 is written as nil and comes back as 9. Add `[Reuse(false)]` to such a member.
- To reload settings, read into a new object. Values that are missing in the data are then set to their defaults.

### Constructors

No special constructor is needed for reading. Tinyhand creates an instance in one of these ways, and then sets the members:

1. `UseServiceProvider = true`: the instance comes from `TinyhandSerializer.ServiceProvider`. Set this property at startup.
2. Types with `required` members, and types that have neither a primary constructor nor a public parameterless constructor: a constructor added by the generator is used. Initializers are executed, but the bodies of your constructors are not.
3. Types with a primary constructor, including records: the primary constructor is called with default arguments (0, null). The default values in the parameter list are not used, so use properties with initializers for defaults.
4. Other types: the public parameterless constructor is called.

### Generated properties and length limits

`Key.PropertyName` generates a property for a field. Tinyhand also implements `partial` properties that have a key.

```csharp
[TinyhandObject]
public partial class Profile
{
    [Key(0, PropertyName = "Name")] // Generates: public string Name { get; set; }
    [MaxLength(20)] // Up to 20 characters.
    private string name = string.Empty;

    [Key(1)]
    [MaxLength(3, 10)] // Up to 3 strings of up to 10 characters.
    public partial string[] Tags { get; set; } = [];
}
```

`[MaxLength]` cuts longer values, without an error, when a generated property is set and when data is read. It supports `string`, one-dimensional arrays, and `List<T>`. It has no effect on ordinary properties, or if you write to the field directly. `Key.PropertyAccessibility` selects a public setter, a protected setter, or no setter.

### Unions

A union serializes different types through a common interface or abstract class. List every type with a unique key:

```csharp
IShape shape = new Circle { Radius = 2 };
byte[] data = TinyhandSerializer.Serialize<IShape>(shape);
IShape? restored = TinyhandSerializer.Deserialize<IShape>(data);

[TinyhandObject]
[TinyhandUnion(0, typeof(Circle))]
[TinyhandUnion(1, typeof(Rectangle))]
public partial interface IShape;

[TinyhandObject]
public partial class Circle : IShape
{
    [Key(0)] public double Radius { get; set; }
}

[TinyhandObject]
public partial class Rectangle : IShape
{
    [Key(0)] public double Width { get; set; }
    [Key(1)] public double Height { get; set; }
}
```

- Use the interface or abstract class as `T` for both writing and reading. The data of `Serialize<Circle>` has no union key.
- A value of a type that is not listed is written **without an error** as a map with a nil key and a nil value. This data, and data with an unknown key, is read like null, or rejected with `UntrustedData`.
- Declare a union member with a string key as nullable (`IShape?`). If the key of a non-nullable member is missing in the data, reading fails, even if the member has an initializer. Null elements of `IShape[]`, and of a `List<IShape>` member, cannot be read either: use `List<IShape?>`.
- `Clone` does not support unions, also not as members. Serialize and deserialize the value instead.

### Callbacks and locks

Callbacks are instance methods without parameters. A derived class does not inherit them.

| Attribute | Called |
| --- | --- |
| `[TinyhandOnSerializing]`, `[TinyhandOnSerialized]` | Before and after the members are written |
| `[TinyhandOnDeserializing]`, `[TinyhandOnDeserialized]` | Before and after the members are read |
| `[TinyhandOnReconstructed]` | After `Reconstruct<T>()`. Reading data also calls it for an object that is created in place of nil, such as an element of `Item[]`, and for a member whose string key is missing, if the member is not nullable or has `[Reconstruct(true)]` |

`LockMemberName` makes Tinyhand hold a lock while it writes or reads the object and calls the callbacks. A new instance is read without the lock. The lock is a field or property of type `Lock`, `object`, or `Arc.Threading.SemaphoreLock`.

```csharp
[TinyhandObject(LockMemberName = nameof(lockObject))]
public partial class Counter
{
    private readonly Lock lockObject = new();

    [Key(0)]
    public int Value { get; set; }

    [TinyhandOnDeserialized]
    private void OnDeserialized() => this.Value = Math.Max(0, this.Value);
}
```

### Cloning and read-only wrappers

`Clone(value)` makes a deep copy without creating binary data. It copies the serialized members only; `[IgnoreMember]` members keep their initial values. It does not call callbacks or enter the lock.

`AddImmutable = true` generates the nested class `Immutable`, which has only getters and the same data format. `value.ToImmutable()` wraps the object itself, so later changes are visible. `value.CloneAndToImmutable()` wraps a copy. Mutable objects returned by the getters can still be changed.

### Exclude mode and signatures

- `[Key(1, Exclude = true)]` removes the member when `TinyhandSerializerOptions.Exclude` is used. Read this data with the same option, because integer keys change their positions.
- `SerializeSignature(value, level)` writes data for a hash or a digital signature. It cannot be deserialized. A member with `[Key(1, Level = n)]` is written only if `level` is `n` or higher.
- **Set `SkipDefaultValues = false` for all types that you sign or hash in this way.** Otherwise, members that are equal to their initializers are left out, and different objects can give the same data.
- Use levels up to 16,777,216. This is the level of normal serialization, so members with a higher level are not saved.
- `GetXxHash3(value)` hashes the binary data. It is not a cryptographic hash, and it returns 0 if serialization fails. Signatures and hashes include members with `Exclude = true`.

## Serializer options

`TinyhandSerializerOptions` is an immutable record. Start with one of these values:

| Value | Use |
| --- | --- |
| `Standard` | Binary data. The initial value of `TinyhandSerializer.DefaultOptions`. |
| `Lz4` | Binary data with LZ4 compression. |
| `Exclude` | Binary data without `Exclude = true` members. |
| `Special` | Binary data; custom serialization code can check `options.IsSpecialMode`. |
| `ConvertToString` | Text with line breaks and indentation. The default of the text methods. |
| `ConvertToSimpleString` | Text on one line. |
| `ConvertToStrictString` | Text on one line, with braces around the whole value. |

Change individual settings with `with`:

```csharp
var options = TinyhandSerializerOptions.Lz4 with { Security = TinyhandSecurity.UntrustedData };
```

Binary methods without an `options` argument use `TinyhandSerializer.DefaultOptions`. This is a global setting, so change it only at startup.

## Text format

```
// Comments: //, #, and /* */.
Name = "Ada"
Age = 36
Ratio = 1.5
Enabled = true
Nickname = null
Color = Green              // Needs EnumAsString = true. Otherwise, use the number.
Data = b"AQID"             // byte[] as Base64Url.
Path = "C:\\temp"          // Escapes: \" \' \\ \/ \b \f \n \r \t \uXXXX
Note = """Line 1
Line 2 has "quotes"."""
Tags = { "a", "b" }        // A group in braces.
Address =                  // A group by indentation. Same as { City = "London", Zip = "N1" }.
  City = "London"
  Zip = "N1"
Servers =                  // Each "+ " starts one group.
  + Host = "s1"
    Port = 80
  + Host = "s2"
    Port = 81
Map = { a = 1, "key 2" = 2 }
```

- Line breaks, spaces, `,`, and `;` separate items.
- Write strings in quotation marks. They are optional only for simple strings, such as `localhost` or `C:\temp`. Strings with spaces or one of `" ' # & ( ) , / ; = { }`, strings that look like numbers (`10.0.0.1`, `2025-01-01`), and `true`, `false`, and `null` need them.
- Objects, arrays, lists, and maps are groups. The braces around the whole text are omitted for `[TinyhandObject]` types only: write `Port = 80`, not `{ Port = 80 }`. Other types need them, such as `{ 1, 2, 3 }` for `List<int>`.
- If a group contains a `=`, every item in it must be `key = value`.
- Up to 48 groups can be nested.
- Empty text is read as an object with default values. A null object is written as `null`, which cannot be read back, so do not write null objects as text.
- Indent with two spaces per level. Tabs and odd numbers of spaces are errors, also inside braces.
- Start the first item in the first column. Spaces or a `/* */` comment in front of an item count as indentation: the item becomes a nested group, which is usually an error.
- Keys are case-sensitive. Enum names are not.
- Hexadecimal numbers and digit separators are not supported.
- A member whose type implements `Arc.IStringConvertible<T>` is written as a string in text, and in its usual form in binary data.
- `DateTime` is a string, such as `"2025-01-02T03:04:05Z"`, and a string without an offset is UTC. `TimeSpan` is a number of ticks. `Guid` and `decimal` are written as binary, not as `"..."` or `1.5`.

Read text with the options that were used to write it. In particular, text written with `ConvertToStrictString` must be read with `ConvertToStrictString`.

**Errors.** Syntax errors, such as a missing `=` or an unclosed brace, have the position in `Message` (`Line: 3, Byte Position: 2, ...`). Values of a wrong type have it in `InnerException.Message` (`... (Line:1 BytePosition:8)`). Some errors, such as numbers that are too large, and syntax errors in text that is longer than `MaximumInputBytes`, have no position. These mistakes are **not** reported:

- Unknown keys and duplicate keys. `UntrustedData` rejects duplicate keys.
- Extra values of an object with integer keys.
- Missing quotation marks in a list: `{ my tag }` is read as two strings. In an object, `Host = my server` is an error.
- Unknown enum names, which are read as 0. To reject them, use `ConvertToString with { Security = TinyhandSecurity.TrustedData.WithValidateStringValues(true) }`.

### Syntax trees

Use `Tinyhand.Tree` to inspect or edit text without a model type. `ContextualInformation` keeps comments and line breaks.

```csharp
using Tinyhand;
using Tinyhand.Tree;

var tree = (Group)TinyhandParser.Parse(
    "Name = \"Ada\" // Display name"u8,
    TinyhandParserOptions.ContextualInformation);

foreach (Element element in tree)
{
    if (element.TryGetRightStringValue("Name", out var name))
    {
        name.Utf16 = "Grace";
    }
}

string document = TinyhandComposer.ComposeToString(tree, TinyhandComposeOption.UseContextualInformation);
// Name="Grace" // Display name
```

- Change the value of the existing element, as in this example. If you replace the element, the comment behind it is lost.
- The layout can change: indented groups are written with braces, and all line breaks become `\n`.
- A name in quotation marks is a `StringValue`, and other names are `IdentifierValue`. Methods such as `TryGetRightStringValue` find only the latter. To create a name with spaces, use `StringValue`.
- `TinyhandSerializer.DeserializeFromElement<T>` converts a tree to an object, and `TinyhandTreeConverter` converts between trees, text, and binary data.
- A tree can also contain groups that mix values and `key = value`, such as `{ "file", path = "a" }`. They cannot be converted to an object or to binary data.

## Streams, buffers, and compression

| API | Memory |
| --- | --- |
| `Serialize(value)` | Returns a new array. |
| `Serialize(IBufferWriter<byte>, value)` | Writes to your buffer. Reuse it to avoid allocations. |
| `Serialize(Stream, value)` | Uses pooled buffers and leaves the stream open. |
| `SerializeToRentMemory(value)` | Returns pooled memory (`Arc.Collections.BytePool.RentedMemory`). You must call `Return()`. |
| `Deserialize<T>(Stream)` | Buffers the rest of the stream. |

```csharp
var rented = TinyhandSerializer.SerializeToRentMemory(person);
try
{
    Person? copy = TinyhandSerializer.Deserialize<Person>(rented.Span);
}
finally
{
    rented.Return();
}
```

**Streams.** Reading starts at the current position and returns the first value. A seekable stream is then positioned after this value, so repeated calls read a sequence of values. However, each call reads the whole rest of the stream, and the input limit applies to the rest too. For many values, read the data into one array and use `out bytesRead`, or write the length before each value. For a stream that cannot seek, such as a network stream, always send the length first and read each message separately.

**LZ4.** Use `TinyhandSerializerOptions.Lz4` for both writing and reading. These options can also read uncompressed data, but compressed data cannot be read without them. Single numbers and `bool` values are not compressed. Text methods ignore compression.

**Writers and readers.** `TinyhandWriter` and `TinyhandReader` are `ref struct` types for custom serialization. Dispose every writer that you create, on the same thread, and do not copy it. Memory from `FlushAndGetReadOnlySequence()` is valid only until the writer is used again or disposed.

## Supported types

| Group | Types |
| --- | --- |
| Values | Numeric types, `Int128`, `UInt128`, `bool`, `char`, `string`, `decimal`, enums, `Nullable<T>`, `BigInteger`, `Complex` |
| Time and identifiers | `DateTime`, `DateTimeOffset`, `TimeSpan`, `Guid`, `Uri`, `Version`, `IPAddress`, `IPEndPoint` |
| Arrays and buffers | Arrays of rank 1 to 4, `Memory<T>`, `ReadOnlyMemory<T>`, `ArraySegment<T>`, `ReadOnlySequence<T>`, `BitArray`, `StringBuilder` |
| Collections | `List`, `LinkedList`, `Queue`, `Stack`, `HashSet`, `SortedSet`, `Dictionary`, `SortedDictionary`, `SortedList`, `ObservableCollection`, `ReadOnlyCollection`, `ReadOnlyObservableCollection`, `ReadOnlyDictionary`, `ConcurrentBag`, `ConcurrentQueue`, `ConcurrentStack`, `ConcurrentDictionary`, and all immutable collections (`ImmutableArray`, `ImmutableList`, ...) |
| Interfaces | `IEnumerable`, `ICollection`, `IList`, `IReadOnlyCollection`, `IReadOnlyList`, `ISet`, `IDictionary`, `IReadOnlyDictionary`, `ILookup`, `IGrouping` (generic versions only), and the interfaces of immutable collections |
| Tuples | `KeyValuePair<TKey, TValue>`, `Tuple<...>`, `ValueTuple<...>` (a member can have up to 7 elements) |
| Others | `Lazy<T>`, `Utf8String`, `KeyValueList<TKey, TValue>`, `Arc.Struct128`, `Arc.Struct256`, and collections of Arc.Collections |

- Your own `ICollection<T>` or `IDictionary<TKey, TValue>` types with a public parameterless constructor are supported as the root value, but not as members (error TG016).
- `object` is supported for simple values and collections of them, as the root value or as an element (`object[]`, `List<object>`). A member cannot be declared as `object`, and `object` does not support your own types. Use a union.
- Non-generic collections (`ArrayList`, `Hashtable`, `IList`), `Type`, delegates, and `ExpandoObject` are not supported.

**Compatibility with MessagePack.** All data is valid MessagePack, and numbers, strings, `byte[]`, arrays, and maps are standard. Some types have their own encoding, so they are not compatible with MessagePack for C#: `DateTime` (extension type 99), large `Int128` and `UInt128` values (96 and 95), `Guid` and `decimal` (16 bytes), and unions (a map with one entry).

## Untrusted data

The default policy, `TinyhandSecurity.TrustedData`, limits sizes and nesting, but it is not intended for data from attackers. For data from a network or a user, use `UntrustedData`:

```csharp
var options = TinyhandSerializerOptions.Standard with { Security = TinyhandSecurity.UntrustedData };
Person? received = TinyhandSerializer.Deserialize<Person>(bytes, options);
```

For text, start with `TinyhandSerializerOptions.ConvertToString` instead of `Standard`.

The limits apply to **reading only**. Larger data is written without an error, but it cannot be read until you raise the limits.

| Limit | `TrustedData` | `UntrustedData` |
| --- | ---: | ---: |
| Nesting depth | 256 | 500 |
| Input size | 64 MiB | 16 MiB |
| Total LZ4 output | 128 MiB | 64 MiB |
| Elements of one array, or pairs of one map | 2,097,152 | 65,536 |
| Total elements (a map pair counts as two) | 4,194,304 | 1,048,576 |
| Size of one string | 16 MiB | 16 MiB |
| Size of one binary value | 64 MiB | 16 MiB |
| Total size of strings and binary values | 128 MiB | 64 MiB |
| Total memory for collection elements | Unlimited | 64 MiB |

`UntrustedData` also enables these checks. Each has a `With...` method, such as `WithRejectDuplicateKeys(false)`:

| Setting | Effect |
| --- | --- |
| `HashCollisionResistant` | Uses hash codes that attackers cannot predict. Dictionaries and sets with `object` keys, or with other key types that have no such hash, are rejected. |
| `ValidateStringValues` | Rejects invalid UTF-8, invalid enum names, and strings that cannot be converted completely. |
| `RejectDuplicateKeys` | Rejects duplicate keys of maps and objects. |
| `RejectUnknownUnionTypes` | Rejects unknown union keys, and the data of types that are not listed in the union, instead of reading them like null. |
| `RequireCompleteInput` | Rejects extra bytes after the value. Streams, readers, and `out bytesRead` still allow them. Text after a value is always rejected. |
| `CheckAvailableStack` | Checks the free stack space before reading a nested value. |
| `SortBeforeInsertion` | Sorts the input before filling a sorted collection, to avoid slow insertions. |

Change the limits if your valid data is larger:

```csharp
var limits = TinyhandDeserializationLimits.UntrustedData with { MaximumCollectionLength = 200_000 };
var security = TinyhandSecurity.UntrustedData.WithLimits(limits).WithMaximumObjectGraphDepth(100);
```

The checks do not replace your own validation. Constructors, setters, and callbacks run while the data is read, and enum numbers and value ranges are not checked. Read into a new object, validate it, and then use it. Limit the number of requests and the reading time of streams in your application.

## Custom serialization

### Your own type

Implement `ITinyhandSerializable<T>`. The generator adds the parts that you do not implement (`ITinyhandReconstructable<T>`, `ITinyhandCloneable<T>`).

```csharp
using Tinyhand;
using Tinyhand.IO;

[TinyhandObject]
public partial class Temperature : ITinyhandSerializable<Temperature>
{
    public double Celsius { get; set; }

    static void ITinyhandSerializable<Temperature>.Serialize(ref TinyhandWriter writer, scoped ref Temperature? value, TinyhandSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNil();
            return;
        }

        writer.Write(value.Celsius);
    }

    static void ITinyhandSerializable<Temperature>.Deserialize(ref TinyhandReader reader, scoped ref Temperature? value, TinyhandSerializerOptions options)
    {
        if (reader.TryReadNil())
        {
            return;
        }

        value ??= new();
        value.Celsius = reader.ReadDouble();
    }
}
```

### A type that you cannot change

Implement `ITinyhandFormatter<T>` and register it at startup:

```csharp
using System.Diagnostics.CodeAnalysis;
using Tinyhand;
using Tinyhand.IO;
using Tinyhand.Resolvers;

GeneratedResolver.Instance.SetFormatter<DirectoryInfo>(new DirectoryInfoFormatter());
byte[] data = TinyhandSerializer.Serialize(new DirectoryInfo("logs"));

public sealed class DirectoryInfoFormatter : ITinyhandFormatter<DirectoryInfo>
{
    public void Serialize(ref TinyhandWriter writer, DirectoryInfo? value, TinyhandSerializerOptions options)
        => writer.Write(value?.ToString()); // A null string is written as nil.

    public void Deserialize(ref TinyhandReader reader, ref DirectoryInfo? value, TinyhandSerializerOptions options)
        => value = reader.ReadString() is { } path ? new(path) : null;

    public DirectoryInfo Reconstruct(TinyhandSerializerOptions options) => new(".");

    [return: NotNullIfNotNull(nameof(value))]
    public DirectoryInfo? Clone(DirectoryInfo? value, TinyhandSerializerOptions options)
        => value is null ? null : new(value.ToString());
}
```

The formatter works for the root value, and for collections that are serialized directly, such as `List<DirectoryInfo>`. The generator does not accept such a type, or a collection of it, as a member (error TG016). Exclude the member and add a private member that converts it:

```csharp
[TinyhandObject]
public partial class Job
{
    [IgnoreMember]
    public DirectoryInfo Folder { get; set; } = new(".");

    [Key(0)]
    private string FolderPath
    {
        get => this.Folder.ToString();
        set => this.Folder = new(value);
    }
}
```

### Rules for custom code

- Write exactly one value. To write several values, start with `WriteArrayHeader(count)` or `WriteMapHeader(count)`.
- Handle null when writing and nil when reading.
- To allow later versions, read the number of elements and call `reader.Skip()` for the elements that you do not know.
- Before you read a nested value or a collection, call `options.Security.IncrementDepth(ref reader)`, and decrement `reader.Depth` in a `finally` block. Call `reader.ReserveCollectionStorage<T>(count)` before you allocate a collection.
- Built-in formatters take precedence over registered ones. To replace a built-in formatter, implement `IFormatterResolver`, pass other types on to `TinyhandSerializerOptions.Standard.Resolver`, and use `Standard with { Resolver = yourResolver }`. Generated code reads and writes simple members, such as `int`, `string`, `DateTime`, and enums, directly and does not ask the resolver for them. The built-in formatters of arrays and lists of such types, such as `int[]` and `List<string>`, do not ask it either.

## NativeAOT and type registration

Set `<PublishAot>true</PublishAot>` and publish the application. No other setup is needed: the generator registers your types and the types that your code serializes, such as `List<Person>`. It follows your own generic methods and types, and the generic methods and types of the libraries that you call. Types that the code only names, and never serializes, are not registered.

A type that is only used inside a method of another assembly or in the code of another source generator, or that another assembly gets as an `object`, cannot be found. If `FormatterNotRegisteredException` is thrown for such a type, copy the line from its message:

```csharp
[assembly: TinyhandRegister(typeof(Dictionary<string, Person>))]
```

Only closed types can be registered, not `Dictionary<,>`. See [NativeAOT notes](doc/NativeAOT.md) (Japanese) for details, and for types that are implemented by another generator (`External = true`).

## Other features

### Type identifiers

`TinyhandTypeIdentifier` serializes values whose type is known only at run time, by a 32-bit identifier of the type:

```csharp
object value = person;
uint id = TinyhandTypeIdentifier.GetTypeIdentifier(value.GetType());
var (_, body) = TinyhandTypeIdentifier.TrySerialize(id, value); // The body is null if it fails.
object? restored = TinyhandTypeIdentifier.TryDeserialize(id, body);
```

`TrySerialize(value)` without an identifier uses the static type of the variable, not the type of the object.

The identifier is calculated from the names of the type and its type arguments, including namespaces. It does not depend on assemblies or .NET versions, but it changes if the type is renamed. Up to version 0.150.0, the identifiers of generic types such as `List<int>` and `int?` also depended on assembly versions.

An identifier can select every registered type. If it comes from an untrusted source, accept only the identifiers that you expect.

### Localized strings and generated members

`HashedString` loads strings from Tinyhand text files and finds them by name or hash. If a string is missing in the current culture, the default culture (`en-US`) is used.

```csharp
HashedString.LoadFile("en-US", "strings-en.tinyhand"); // Dialog = { Ok = "OK" }
HashedString.LoadFile("ja-JP", "strings-ja.tinyhand");
HashedString.TrySetCurrentCulture("ja-JP");
string ok = HashedString.Get("Dialog.Ok");
```

Two attributes generate members of a partial class from a text file. The path is relative to the source file.

- `[TinyhandGenerateHash("strings-en.tinyhand")]` generates a static property with the hash of each string, so the compiler checks the names in `HashedString.Get(Strings.Dialog.Ok)`.
- `[TinyhandGenerateMember("data.tinyhand")]` generates static properties with the values of the file.

### Structural objects and journals

`[TinyhandObject(Structural = true)]` connects objects to a tree and records changes. When a generated property is set, the change is written to the journal of the root. `JournalHelper.ReplayJournal` applies a journal to an object.

```csharp
using Tinyhand.IO;

var root = new JournalTester();
var counter = new ScoreCounter();
((IStructuralObject)counter).SetupStructure(root); // Connects the object and its children to the root.
counter.Score = 5; // Written to the journal.

var copy = new ScoreCounter();
bool success = JournalHelper.ReplayJournal(copy, root.GetJournal()); // copy.Score is 5.

[TinyhandObject(Structural = true)]
public partial class ScoreCounter
{
    [Key(0)]
    public partial int Score { get; set; }
}
```

- `JournalTester` keeps the journal in memory, for tests. To store it, implement `IStructuralRoot` and `IStructuralObject` in one class. The comments of `IStructuralRoot` contain an example.
- Only generated properties (`Key.PropertyName` or `partial` properties) record changes.
- Child objects need `Structural = true` and an integer key.
- Objects in a collection are not connected, and `Add` or `Remove` is not recorded. Assign a new collection to a generated property to record it.
- `ITinyhandCustomJournal` adds your own records.

See [the journal tests](XUnitTest/Tests/JournalTest.cs) for more examples.

### Tinyhand Processor

[TinyhandProcessor](TinyhandProcessor) is a separate tool that executes scripts written in Tinyhand text, such as updating language files. See [the examples](TinyhandProcessor/Example) and [TestPlugin](TestPlugin).

```sh
dotnet run --project TinyhandProcessor/TinyhandProcessor.csproj -- script.tinyhand
```

## Cautions

**Data that changes or gets lost**

- A null member with a non-null initializer comes back as the initializer value.
- Null elements of `string[]` and `List<string>` come back as empty strings. Null elements of an array of a class type (`Item[]`), and of a `List<Item>` member, come back as new objects.
- To keep null elements, declare a member as `string?[]`, `List<string?>`, `Item?[]`, or `List<Item?>`. Arrays and lists of these types, such as `Item?[][]`, also work. As the root value, or inside another type such as a dictionary or a tuple, only `List<Item?>` keeps them.
- `Memory<T>`, `ReadOnlyMemory<T>`, `ArraySegment<T>`, and `ReadOnlySequence<T>` never keep null elements: null strings come back as empty strings, and null objects of a class type as new objects.
- Default values are written as nil. In [existing objects](#reading-into-existing-objects), nil keeps the current value.
- `Serialize<Base>(derived)` writes only the members of `Base`. Use a union to keep the derived type.
- A value of a type that is not listed in its union is lost without an error when it is written. The data is read like null, or rejected with `UntrustedData`.
- `[MaxLength]` cuts values without an error.
- Unknown keys and a few other mistakes in text are not reported. See [Text format](#text-format).
- The limits of `TinyhandSecurity` apply to reading only, so data can be written that is too large to be read.
- References are not tracked. An object that is referenced twice is written twice. A **circular reference overflows the stack** and terminates the process.
- After reading, a member of an interface type can have another concrete type. For example, `IEnumerable<int>` returns an array.
- `UntrustedData` replaces the comparer of a dictionary or a set. A case-insensitive dictionary becomes case-sensitive.

**Changes that break existing data**

- Changing or reusing keys, and changing the types of members.
- Changing initializers, because default values are written as nil.
- Renaming members if their names are the keys, and renaming enum members with `EnumAsString`.
- Switching between integer and string keys, and changing `EnumAsString`.
- Renaming types if `TinyhandTypeIdentifier` is used.
- Changing the options, such as `Lz4` or `Exclude`.

**Threads and memory**

- The static methods can be used from several threads. An object must not be changed while it is serialized; use `LockMemberName` if this can happen.
- `TinyhandSerializer.DefaultOptions` and `ServiceProvider` are global. Set them at startup.
- Call `Return()` once for each result of `SerializeToRentMemory`, and do not use the memory after that.

## Troubleshooting

Compiler messages:

| ID | Cause and solution |
| --- | --- |
| TG001, TG002 | The type or a containing type is not `partial`. |
| TG004 | A property without a setter has a key. Add a setter, or use a readonly field. Indexers, explicit interface implementations, and members of type `dynamic`, a pointer, or a fixed buffer cannot have a key. |
| TG007 | A public member has no key. Add `[Key]` or `[IgnoreMember]`, or set `ImplicitMemberNameAsKey` or `ExplicitKeysOnly`. |
| TG008, TG010, TG012 | Integer and string keys are mixed, or a key is used twice (also in base types). |
| TG013, TG014 | There are large gaps between integer keys, or a key is not between 0 and 5000. |
| TG016 | The type of a member is not supported. Add `[TinyhandObject]` to it, or see [Custom serialization](#custom-serialization). |
| TG029 to TG034 | A union is not an interface or an abstract class, or a listed type is invalid or has no `[TinyhandObject]`. |
| TG039 | A key is reserved by the base type. |
| TG041 to TG044 | The text file of `TinyhandGenerateMember` or `TinyhandGenerateHash` is missing or invalid. |
| TG045, TG048 | `[MaxLength]` has no effect: the type is not supported, or the property is not generated. |
| TG049 to TG051 | The member in `LockMemberName` does not exist, is not accessible, is static, or is a value type. |
| TG053, TG054 | A callback has parameters, is static or generic, is an explicit interface implementation, or has two callback attributes. |
| TG059 | A readonly field has a key. Set `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>`. |
| THAOT001 to THAOT004 | A type cannot be registered. See [NativeAOT notes](doc/NativeAOT.md). |

Exceptions, usually as the `InnerException` of `TinyhandException`:

| Exception or message | Cause and solution |
| --- | --- |
| `FormatterNotRegisteredException` | The type has no `[TinyhandObject]`, or it is an enum, an array, a collection or a generic type that needs `[assembly: TinyhandRegister]`. The message contains the line. |
| `TinyhandUnexpectedCodeException` | The data does not match the type: a wrong type, other keys (integer or string), or LZ4 data that is read without `Lz4`. In text, the whole object is in braces, or it has no `=`. |
| `Unexpected element type` | A value in the text has a wrong type, or the braces of a group are missing. |
| `Every item of this group must be "key = value"`, `The text has more than one value` | Quotation marks, a `=`, or braces are missing in the text, or there are spaces in front of the first item. |
| `The indent must be even` | The text uses tabs or an odd number of spaces. |
| `The maximum indentation depth (48) has been reached` | The text has too many nested groups. Use binary data. |
| `... exceeds the ... limit`, `... exceeds the maximum ... length` | The data is larger than the [limits](#untrusted-data). |
| `InsufficientExecutionStackException` | The data is nested too deeply. |

## Repository

| Folder | Content |
| --- | --- |
| [Tinyhand](Tinyhand), [TinyhandGenerator](TinyhandGenerator) | The library and the source generator |
| [QuickStart](QuickStart) | Small examples |
| [XUnitTest](XUnitTest) | Tests, which also show how each feature is used |
| [NativeAotTest](NativeAotTest) | NativeAOT test; see [NativeAOT notes](doc/NativeAOT.md) |
| [Benchmark](Benchmark) | Benchmarks, with [saved results](Benchmark/ChampionData) |

```sh
dotnet build Tinyhand.slnx
dotnet test --project XUnitTest/XUnitTest.csproj
dotnet run --project Benchmark/Benchmark.csproj -c Release -- --filter '*H2HBenchmark*' --job short
```

To use the projects instead of the package, reference both of them:

```xml
<ItemGroup>
  <ProjectReference Include="../Tinyhand/Tinyhand/Tinyhand.csproj" />
  <ProjectReference Include="../Tinyhand/TinyhandGenerator/TinyhandGenerator.csproj"
                    OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
</ItemGroup>
```

Tinyhand is licensed under the [MIT license](LICENSE).

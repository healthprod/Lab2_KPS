using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;


namespace GreetingConsoleApp
{
    public class Person
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Gender { get; set; } = string.Empty; 
        public int Age { get; set; }
        public List<string> Hobbies { get; set; } = new List<string>();
        public List<int> Friends { get; set; } = new List<int>();
    }

    public class GreetingTemplate
    {
        public int Id { get; set; }
        public string Text { get; set; } = string.Empty;
        public string Gender { get; set; } = "Any";
        public int MinAge { get; set; }
        public int MaxAge { get; set; }
        public string HobbyKeyword { get; set; } = "Any";
    }

    public class GreetingRecord
    {
        public int Id { get; set; }
        public int PersonId { get; set; }
        public string EventName { get; set; } = string.Empty;
        public string GreetingText { get; set; } = string.Empty;
        public DateTime SentDate { get; set; }
    }

    public static class Database
    {
        public const string FileName = "greetings.db";
        public static string ConnectionString => $"Data Source={FileName}";

        public static void Initialize()
        {
            using var connection = new SqliteConnection(ConnectionString);
            connection.Open();

            var commands = new[]
            {
                @"
                CREATE TABLE IF NOT EXISTS Persons (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Name TEXT NOT NULL,
                    Gender TEXT NOT NULL,
                    Age INTEGER NOT NULL
                );",

                @"
                CREATE TABLE IF NOT EXISTS PersonHobbies (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    PersonId INTEGER NOT NULL,
                    Hobby TEXT NOT NULL,
                    FOREIGN KEY(PersonId) REFERENCES Persons(Id) ON DELETE CASCADE
                );",

                @"
                CREATE TABLE IF NOT EXISTS PersonFriends (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    PersonId INTEGER NOT NULL,
                    FriendPersonId INTEGER NOT NULL,
                    FOREIGN KEY(PersonId) REFERENCES Persons(Id) ON DELETE CASCADE,
                    FOREIGN KEY(FriendPersonId) REFERENCES Persons(Id) ON DELETE CASCADE
                );",

                @"
                CREATE TABLE IF NOT EXISTS GreetingTemplates (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Text TEXT NOT NULL,
                    Gender TEXT NOT NULL,
                    MinAge INTEGER NOT NULL,
                    MaxAge INTEGER NOT NULL,
                    HobbyKeyword TEXT NOT NULL
                );",

                @"
                CREATE TABLE IF NOT EXISTS GreetingHistory (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    PersonId INTEGER NOT NULL,
                    EventName TEXT NOT NULL,
                    GreetingText TEXT NOT NULL,
                    SentDate TEXT NOT NULL,
                    FOREIGN KEY(PersonId) REFERENCES Persons(Id) ON DELETE CASCADE
                );"
            };

            foreach (var sql in commands)
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }
        }
    }

    public class ContactRepository
    {
        private readonly string _connectionString;

        public ContactRepository(string connectionString)
        {
            _connectionString = connectionString;
        }

        public int AddPerson(Person person)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();
            using var transaction = connection.BeginTransaction();

            var insertPerson = connection.CreateCommand();
            insertPerson.Transaction = transaction;
            insertPerson.CommandText = @"
                INSERT INTO Persons (Name, Gender, Age)
                VALUES ($name, $gender, $age);
                SELECT last_insert_rowid();";
            insertPerson.Parameters.AddWithValue("$name", person.Name.Trim());
            insertPerson.Parameters.AddWithValue("$gender", person.Gender.Trim());
            insertPerson.Parameters.AddWithValue("$age", person.Age);

            var personId = Convert.ToInt32(insertPerson.ExecuteScalar());

            foreach (var hobby in person.Hobbies.Where(h => !string.IsNullOrWhiteSpace(h)).Select(h => h.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var hobbyCmd = connection.CreateCommand();
                hobbyCmd.Transaction = transaction;
                hobbyCmd.CommandText = @"
                    INSERT INTO PersonHobbies (PersonId, Hobby)
                    VALUES ($personId, $hobby);";
                hobbyCmd.Parameters.AddWithValue("$personId", personId);
                hobbyCmd.Parameters.AddWithValue("$hobby", hobby);
                hobbyCmd.ExecuteNonQuery();
            }

            foreach (var friendId in person.Friends.Distinct())
            {
                AddFriendRelationInternal(connection, transaction, personId, friendId);
            }

            transaction.Commit();
            return personId;
        }

        public void UpdatePerson(Person person)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();
            using var transaction = connection.BeginTransaction();

            var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = @"
                UPDATE Persons
                SET Name = $name, Gender = $gender, Age = $age
                WHERE Id = $id;";
            update.Parameters.AddWithValue("$id", person.Id);
            update.Parameters.AddWithValue("$name", person.Name.Trim());
            update.Parameters.AddWithValue("$gender", person.Gender.Trim());
            update.Parameters.AddWithValue("$age", person.Age);
            update.ExecuteNonQuery();

            var deleteHobbies = connection.CreateCommand();
            deleteHobbies.Transaction = transaction;
            deleteHobbies.CommandText = "DELETE FROM PersonHobbies WHERE PersonId = $personId;";
            deleteHobbies.Parameters.AddWithValue("$personId", person.Id);
            deleteHobbies.ExecuteNonQuery();

            foreach (var hobby in person.Hobbies.Where(h => !string.IsNullOrWhiteSpace(h)).Select(h => h.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var hobbyCmd = connection.CreateCommand();
                hobbyCmd.Transaction = transaction;
                hobbyCmd.CommandText = @"
                    INSERT INTO PersonHobbies (PersonId, Hobby)
                    VALUES ($personId, $hobby);";
                hobbyCmd.Parameters.AddWithValue("$personId", person.Id);
                hobbyCmd.Parameters.AddWithValue("$hobby", hobby);
                hobbyCmd.ExecuteNonQuery();
            }

            var deleteFriends = connection.CreateCommand();
            deleteFriends.Transaction = transaction;
            deleteFriends.CommandText = @"
                DELETE FROM PersonFriends
                WHERE PersonId = $personId OR FriendPersonId = $personId;";
            deleteFriends.Parameters.AddWithValue("$personId", person.Id);
            deleteFriends.ExecuteNonQuery();

            foreach (var friendId in person.Friends.Distinct())
            {
                AddFriendRelationInternal(connection, transaction, person.Id, friendId);
            }

            transaction.Commit();
        }

        public void DeletePerson(int id)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM Persons WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }

        public Person? GetPerson(int id)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT Id, Name, Gender, Age FROM Persons WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", id);

            using var reader = cmd.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            var person = new Person
            {
                Id = reader.GetInt32(0),
                Name = reader.GetString(1),
                Gender = reader.GetString(2),
                Age = reader.GetInt32(3)
            };

            person.Hobbies = GetHobbies(connection, person.Id);
            person.Friends = GetFriends(connection, person.Id);
            return person;
        }

        public List<Person> GetAllPersons()
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var persons = new List<Person>();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT Id, Name, Gender, Age FROM Persons ORDER BY Name;";
            using var reader = cmd.ExecuteReader();

            while (reader.Read())
            {
                persons.Add(new Person
                {
                    Id = reader.GetInt32(0),
                    Name = reader.GetString(1),
                    Gender = reader.GetString(2),
                    Age = reader.GetInt32(3)
                });
            }

            foreach (var person in persons)
            {
                person.Hobbies = GetHobbies(connection, person.Id);
                person.Friends = GetFriends(connection, person.Id);
            }

            return persons;
        }

        private static List<string> GetHobbies(SqliteConnection connection, int personId)
        {
            var hobbies = new List<string>();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT Hobby FROM PersonHobbies WHERE PersonId = $personId ORDER BY Hobby;";
            cmd.Parameters.AddWithValue("$personId", personId);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                hobbies.Add(reader.GetString(0));
            }

            return hobbies;
        }

        private static List<int> GetFriends(SqliteConnection connection, int personId)
        {
            var friends = new HashSet<int>();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT PersonId, FriendPersonId
                FROM PersonFriends
                WHERE PersonId = $personId OR FriendPersonId = $personId;";
            cmd.Parameters.AddWithValue("$personId", personId);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var left = reader.GetInt32(0);
                var right = reader.GetInt32(1);
                if (left == personId)
                {
                    friends.Add(right);
                }
                else
                {
                    friends.Add(left);
                }
            }

            return friends.OrderBy(x => x).ToList();
        }

        private static void AddFriendRelationInternal(SqliteConnection connection, SqliteTransaction transaction, int firstId, int secondId)
        {
            if (firstId == secondId || firstId <= 0 || secondId <= 0)
            {
                return;
            }

            var minId = Math.Min(firstId, secondId);
            var maxId = Math.Max(firstId, secondId);

            var check = connection.CreateCommand();
            check.Transaction = transaction;
            check.CommandText = @"
                SELECT COUNT(*)
                FROM PersonFriends
                WHERE PersonId = $firstId AND FriendPersonId = $secondId;";
            check.Parameters.AddWithValue("$firstId", minId);
            check.Parameters.AddWithValue("$secondId", maxId);

            var exists = Convert.ToInt32(check.ExecuteScalar()) > 0;
            if (exists)
            {
                return;
            }

            var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = @"
                INSERT INTO PersonFriends (PersonId, FriendPersonId)
                VALUES ($firstId, $secondId);";
            insert.Parameters.AddWithValue("$firstId", minId);
            insert.Parameters.AddWithValue("$secondId", maxId);
            insert.ExecuteNonQuery();
        }
    }

    public class TemplateRepository
    {
        private readonly string _connectionString;

        public TemplateRepository(string connectionString)
        {
            _connectionString = connectionString;
        }

        public int AddTemplate(GreetingTemplate template)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO GreetingTemplates (Text, Gender, MinAge, MaxAge, HobbyKeyword)
                VALUES ($text, $gender, $minAge, $maxAge, $hobbyKeyword);
                SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("$text", template.Text.Trim());
            cmd.Parameters.AddWithValue("$gender", template.Gender.Trim());
            cmd.Parameters.AddWithValue("$minAge", template.MinAge);
            cmd.Parameters.AddWithValue("$maxAge", template.MaxAge);
            cmd.Parameters.AddWithValue("$hobbyKeyword", template.HobbyKeyword.Trim());

            return Convert.ToInt32(cmd.ExecuteScalar());
        }

        public void DeleteTemplate(int id)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM GreetingTemplates WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }

        public List<GreetingTemplate> GetTemplates()
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var templates = new List<GreetingTemplate>();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT Id, Text, Gender, MinAge, MaxAge, HobbyKeyword
                FROM GreetingTemplates
                ORDER BY Id;";

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                templates.Add(new GreetingTemplate
                {
                    Id = reader.GetInt32(0),
                    Text = reader.GetString(1),
                    Gender = reader.GetString(2),
                    MinAge = reader.GetInt32(3),
                    MaxAge = reader.GetInt32(4),
                    HobbyKeyword = reader.GetString(5)
                });
            }

            return templates;
        }

        public GreetingTemplate? GetTemplate(int id)
        {
            return GetTemplates().FirstOrDefault(t => t.Id == id);
        }
    }

    public class GreetingHistory
    {
        private readonly string _connectionString;

        public GreetingHistory(string connectionString)
        {
            _connectionString = connectionString;
        }

        public void AddRecord(GreetingRecord record)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO GreetingHistory (PersonId, EventName, GreetingText, SentDate)
                VALUES ($personId, $eventName, $greetingText, $sentDate);";
            cmd.Parameters.AddWithValue("$personId", record.PersonId);
            cmd.Parameters.AddWithValue("$eventName", record.EventName.Trim());
            cmd.Parameters.AddWithValue("$greetingText", record.GreetingText.Trim());
            cmd.Parameters.AddWithValue("$sentDate", record.SentDate.ToString("o", CultureInfo.InvariantCulture));
            cmd.ExecuteNonQuery();
        }

        public bool WasUsedForPerson(int personId, string text)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT COUNT(*)
                FROM GreetingHistory
                WHERE PersonId = $personId AND GreetingText = $text;";
            cmd.Parameters.AddWithValue("$personId", personId);
            cmd.Parameters.AddWithValue("$text", text);

            return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
        }

        public bool WasUsedForFriends(Person person, string text)
        {
            if (person.Friends.Count == 0)
            {
                return false;
            }

            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            foreach (var friendId in person.Friends)
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = @"
                    SELECT COUNT(*)
                    FROM GreetingHistory
                    WHERE PersonId = $friendId AND GreetingText = $text;";
                cmd.Parameters.AddWithValue("$friendId", friendId);
                cmd.Parameters.AddWithValue("$text", text);

                if (Convert.ToInt32(cmd.ExecuteScalar()) > 0)
                {
                    return true;
                }
            }

            return false;
        }

        public List<GreetingRecord> GetRecordsForPerson(int personId)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var records = new List<GreetingRecord>();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT Id, PersonId, EventName, GreetingText, SentDate
                FROM GreetingHistory
                WHERE PersonId = $personId
                ORDER BY SentDate DESC;";
            cmd.Parameters.AddWithValue("$personId", personId);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                records.Add(new GreetingRecord
                {
                    Id = reader.GetInt32(0),
                    PersonId = reader.GetInt32(1),
                    EventName = reader.GetString(2),
                    GreetingText = reader.GetString(3),
                    SentDate = DateTime.Parse(reader.GetString(4), null, DateTimeStyles.RoundtripKind)
                });
            }

            return records;
        }

        public List<GreetingRecord> GetAllRecords()
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var records = new List<GreetingRecord>();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT Id, PersonId, EventName, GreetingText, SentDate
                FROM GreetingHistory
                ORDER BY SentDate DESC;";

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                records.Add(new GreetingRecord
                {
                    Id = reader.GetInt32(0),
                    PersonId = reader.GetInt32(1),
                    EventName = reader.GetString(2),
                    GreetingText = reader.GetString(3),
                    SentDate = DateTime.Parse(reader.GetString(4), null, DateTimeStyles.RoundtripKind)
                });
            }

            return records;
        }
    }

    public class GreetingGenerator
    {
        private readonly TemplateRepository _templateRepository;
        private readonly GreetingHistory _history;

        public GreetingGenerator(TemplateRepository templateRepository, GreetingHistory history)
        {
            _templateRepository = templateRepository;
            _history = history;
        }

        public string GenerateGreeting(Person person, string eventName)
        {
            if (string.IsNullOrWhiteSpace(eventName))
            {
                return "Название события не может быть пустым.";
            }

            var templates = FilterTemplates(person);
            foreach (var template in templates)
            {
                var text = BuildGreeting(person, template, eventName);

                if (_history.WasUsedForPerson(person.Id, text))
                {
                    continue;
                }

                if (_history.WasUsedForFriends(person, text))
                {
                    continue;
                }

                _history.AddRecord(new GreetingRecord
                {
                    PersonId = person.Id,
                    EventName = eventName,
                    GreetingText = text,
                    SentDate = DateTime.Now
                });

                return text;
            }

            return "Не найдено уникальное поздравление для выбранного человека.";
        }

        public List<GreetingTemplate> FilterTemplates(Person person)
        {
            var templates = _templateRepository.GetTemplates();
            return templates
                .Where(t =>
                    (t.Gender.Equals("Any", StringComparison.OrdinalIgnoreCase) ||
                     t.Gender.Equals(person.Gender, StringComparison.OrdinalIgnoreCase)) &&
                    person.Age >= t.MinAge &&
                    person.Age <= t.MaxAge &&
                    (t.HobbyKeyword.Equals("Any", StringComparison.OrdinalIgnoreCase) ||
                     person.Hobbies.Any(h => h.Equals(t.HobbyKeyword, StringComparison.OrdinalIgnoreCase))))
                .OrderBy(t => t.Id)
                .ToList();
        }

        public string BuildGreeting(Person person, GreetingTemplate template, string eventName)
        {
            return template.Text
                .Replace("{NAME}", person.Name)
                .Replace("{EVENT}", eventName);
        }
    }

    public static class Program
    {
        public static void Main()
        {
            Database.Initialize();

            var contactRepository = new ContactRepository(Database.ConnectionString);
            var templateRepository = new TemplateRepository(Database.ConnectionString);
            var history = new GreetingHistory(Database.ConnectionString);
            var generator = new GreetingGenerator(templateRepository, history);

            RunMainMenu(contactRepository, templateRepository, history, generator);
        }

        private static void RunMainMenu(
            ContactRepository contactRepository,
            TemplateRepository templateRepository,
            GreetingHistory history,
            GreetingGenerator generator)
        {
            while (true)
            {
                Console.Clear();
                Console.WriteLine("=== Автоматизированная система поздравления друзей и коллег ===");
                Console.WriteLine("1. Контакты");
                Console.WriteLine("2. Шаблоны поздравлений");
                Console.WriteLine("3. Сгенерировать поздравление");
                Console.WriteLine("4. История поздравлений");
                Console.WriteLine("0. Выход");
                Console.Write("Выберите пункт: ");

                var choice = Console.ReadLine();
                Console.WriteLine();

                switch (choice)
                {
                    case "1":
                        RunContactsMenu(contactRepository);
                        break;
                    case "2":
                        RunTemplatesMenu(templateRepository);
                        break;
                    case "3":
                        GenerateGreetingFlow(contactRepository, generator);
                        break;
                    case "4":
                        ShowHistoryMenu(contactRepository, history);
                        break;
                    case "0":
                        return;
                    default:
                        PrintMessage("Неверный пункт меню.");
                        break;
                }
            }
        }

        private static void RunContactsMenu(ContactRepository contactRepository)
        {
            while (true)
            {
                Console.Clear();
                Console.WriteLine("=== Контакты ===");
                Console.WriteLine("1. Показать все контакты");
                Console.WriteLine("2. Добавить контакт");
                Console.WriteLine("3. Редактировать контакт");
                Console.WriteLine("4. Удалить контакт");
                Console.WriteLine("0. Назад");
                Console.Write("Выберите пункт: ");

                var choice = Console.ReadLine();
                Console.WriteLine();

                switch (choice)
                {
                    case "1":
                        ShowAllContacts(contactRepository);
                        break;
                    case "2":
                        AddContact(contactRepository);
                        break;
                    case "3":
                        EditContact(contactRepository);
                        break;
                    case "4":
                        DeleteContact(contactRepository);
                        break;
                    case "0":
                        return;
                    default:
                        PrintMessage("Неверный пункт меню.");
                        break;
                }
            }
        }

        private static void ShowAllContacts(ContactRepository contactRepository)
        {
            var persons = contactRepository.GetAllPersons();
            if (persons.Count == 0)
            {
                PrintMessage("Контактов пока нет.");
                return;
            }

            Console.WriteLine("Список контактов:");
            foreach (var person in persons)
            {
                var hobbies = person.Hobbies.Count > 0 ? string.Join(", ", person.Hobbies) : "нет";
                var friends = person.Friends.Count > 0 ? string.Join(", ", person.Friends) : "нет";
                Console.WriteLine($"ID: {person.Id} | {person.Name} | Пол: {person.Gender} | Возраст: {person.Age}");
                Console.WriteLine($"  Увлечения: {hobbies}");
                Console.WriteLine($"  Знакомые (ID): {friends}");
            }

            WaitForEnter();
        }

        private static void AddContact(ContactRepository contactRepository)
        {
            Console.WriteLine("=== Добавление контакта ===");
            var person = ReadPersonFields(contactRepository, existingPerson: null);
            if (person == null)
            {
                PrintMessage("Добавление отменено.");
                return;
            }

            var id = contactRepository.AddPerson(person);
            PrintMessage($"Контакт успешно добавлен. ID = {id}");
        }

        private static void EditContact(ContactRepository contactRepository)
        {
            Console.Write("Введите ID контакта для редактирования: ");
            if (!int.TryParse(Console.ReadLine(), out var id))
            {
                PrintMessage("Некорректный ID.");
                return;
            }

            var existing = contactRepository.GetPerson(id);
            if (existing == null)
            {
                PrintMessage("Контакт не найден.");
                return;
            }

            var updated = ReadPersonFields(contactRepository, existing);
            if (updated == null)
            {
                PrintMessage("Редактирование отменено.");
                return;
            }

            updated.Id = existing.Id;
            contactRepository.UpdatePerson(updated);
            PrintMessage("Контакт обновлен.");
        }

        private static void DeleteContact(ContactRepository contactRepository)
        {
            Console.Write("Введите ID контакта для удаления: ");
            if (!int.TryParse(Console.ReadLine(), out var id))
            {
                PrintMessage("Некорректный ID.");
                return;
            }

            var existing = contactRepository.GetPerson(id);
            if (existing == null)
            {
                PrintMessage("Контакт не найден.");
                return;
            }

            Console.Write($"Удалить контакт '{existing.Name}'? (y/n): ");
            var confirm = Console.ReadLine();
            if (!string.Equals(confirm, "y", StringComparison.OrdinalIgnoreCase))
            {
                PrintMessage("Удаление отменено.");
                return;
            }

            contactRepository.DeletePerson(id);
            PrintMessage("Контакт удален.");
        }

        private static Person? ReadPersonFields(ContactRepository contactRepository, Person? existingPerson)
        {
            var isEdit = existingPerson != null;

            var name = ReadNonEmptyString(
                isEdit ? $"Имя [{existingPerson!.Name}]: " : "Имя: ",
                isEdit ? existingPerson!.Name : null);
            if (name == null)
            {
                return null;
            }

            var gender = ReadGender(
                isEdit ? $"Пол (Male/Female/Any) [{existingPerson!.Gender}]: " : "Пол (Male/Female/Any): ",
                isEdit ? existingPerson!.Gender : null);
            if (gender == null)
            {
                return null;
            }

            var age = ReadAge(
                isEdit ? $"Возраст [{existingPerson!.Age}]: " : "Возраст: ",
                isEdit ? existingPerson!.Age : null);
            if (age == null)
            {
                return null;
            }

            var hobbiesPrompt = isEdit
                ? $"Увлечения через запятую [{string.Join(", ", existingPerson!.Hobbies)}]: "
                : "Увлечения через запятую (можно пусто): ";
            Console.Write(hobbiesPrompt);
            var hobbiesInput = Console.ReadLine();
            var hobbies = hobbiesInput
                    .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(h => h.Trim())
                    .Where(h => h.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

            var allPersons = contactRepository.GetAllPersons();
            if (isEdit)
            {
                allPersons = allPersons.Where(p => p.Id != existingPerson!.Id).ToList();
            }

            if (allPersons.Count > 0)
            {
                Console.WriteLine("Доступные контакты для связи как знакомых:");
                foreach (var p in allPersons)
                {
                    Console.WriteLine($"{p.Id}. {p.Name}");
                }
            }
            else
            {
                Console.WriteLine("Пока нет других контактов, которых можно добавить как знакомых.");
            }

            var friendsPrompt = isEdit
                ? $"ID знакомых через запятую [{string.Join(", ", existingPerson!.Friends)}]: "
                : "ID знакомых через запятую (можно пусто): ";
            Console.Write(friendsPrompt);
            var friendsInput = Console.ReadLine();

            List<int> friends;
            if (string.IsNullOrWhiteSpace(friendsInput))
            {
                friends = isEdit ? new List<int>(existingPerson!.Friends) : new List<int>();
            }
            else
            {
                friends = new List<int>();
                var parts = friendsInput
                        .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(p => p.Trim())
                        .Where(p => p.Length > 0)
                        .ToArray();
                foreach (var part in parts)
                {
                    if (!int.TryParse(part, out var friendId))
                    {
                        PrintMessage("Один из ID знакомых введен некорректно.");
                        return null;
                    }

                    if (!allPersons.Any(p => p.Id == friendId))
                    {
                        PrintMessage($"Контакт с ID {friendId} не найден среди доступных знакомых.");
                        return null;
                    }

                    if (!friends.Contains(friendId))
                    {
                        friends.Add(friendId);
                    }
                }
            }

            return new Person
            {
                Name = name,
                Gender = gender,
                Age = age.Value,
                Hobbies = hobbies,
                Friends = friends
            };
        }

        private static void RunTemplatesMenu(TemplateRepository templateRepository)
        {
            while (true)
            {
                Console.Clear();
                Console.WriteLine("=== Шаблоны поздравлений ===");
                Console.WriteLine("1. Показать все шаблоны");
                Console.WriteLine("2. Добавить шаблон");
                Console.WriteLine("3. Удалить шаблон");
                Console.WriteLine("0. Назад");
                Console.Write("Выберите пункт: ");

                var choice = Console.ReadLine();
                Console.WriteLine();

                switch (choice)
                {
                    case "1":
                        ShowTemplates(templateRepository);
                        break;
                    case "2":
                        AddTemplate(templateRepository);
                        break;
                    case "3":
                        DeleteTemplate(templateRepository);
                        break;
                    case "0":
                        return;
                    default:
                        PrintMessage("Неверный пункт меню.");
                        break;
                }
            }
        }

        private static void ShowTemplates(TemplateRepository templateRepository)
        {
            var templates = templateRepository.GetTemplates();
            if (templates.Count == 0)
            {
                PrintMessage("Шаблонов пока нет.");
                return;
            }

            foreach (var template in templates)
            {
                Console.WriteLine($"ID: {template.Id}");
                Console.WriteLine($"  Текст: {template.Text}");
                Console.WriteLine($"  Пол: {template.Gender}");
                Console.WriteLine($"  Возраст: {template.MinAge}-{template.MaxAge}");
                Console.WriteLine($"  Увлечение: {template.HobbyKeyword}");
            }

            WaitForEnter();
        }

        private static void AddTemplate(TemplateRepository templateRepository)
        {
            Console.WriteLine("=== Добавление шаблона ===");
            Console.WriteLine("Подсказка: используйте {NAME} и {EVENT} внутри текста.");

            var text = ReadNonEmptyString("Текст шаблона: ", null);
            if (text == null)
            {
                PrintMessage("Добавление отменено.");
                return;
            }

            var gender = ReadGender("Пол (Male/Female/Any): ", null);
            if (gender == null)
            {
                PrintMessage("Добавление отменено.");
                return;
            }

            var minAge = ReadAge("Минимальный возраст: ", null);
            var maxAge = ReadAge("Максимальный возраст: ", null);
            if (minAge == null || maxAge == null)
            {
                PrintMessage("Добавление отменено.");
                return;
            }

            if (minAge > maxAge)
            {
                PrintMessage("Минимальный возраст не может быть больше максимального.");
                return;
            }

            Console.Write("Ключевое увлечение (или Any): ");
            var hobbyKeyword = Console.ReadLine();
            if (string.IsNullOrWhiteSpace(hobbyKeyword))
            {
                hobbyKeyword = "Any";
            }

            var template = new GreetingTemplate
            {
                Text = text,
                Gender = gender,
                MinAge = minAge.Value,
                MaxAge = maxAge.Value,
                HobbyKeyword = hobbyKeyword.Trim()
            };

            var id = templateRepository.AddTemplate(template);
            PrintMessage($"Шаблон успешно добавлен. ID = {id}");
        }

        private static void DeleteTemplate(TemplateRepository templateRepository)
        {
            Console.Write("Введите ID шаблона для удаления: ");
            if (!int.TryParse(Console.ReadLine(), out var id))
            {
                PrintMessage("Некорректный ID.");
                return;
            }

            var template = templateRepository.GetTemplate(id);
            if (template == null)
            {
                PrintMessage("Шаблон не найден.");
                return;
            }

            Console.WriteLine($"Шаблон: {template.Text}");
            Console.Write("Удалить? (y/n): ");
            var confirm = Console.ReadLine();
            if (!string.Equals(confirm, "y", StringComparison.OrdinalIgnoreCase))
            {
                PrintMessage("Удаление отменено.");
                return;
            }

            templateRepository.DeleteTemplate(id);
            PrintMessage("Шаблон удален.");
        }

        private static void GenerateGreetingFlow(ContactRepository contactRepository, GreetingGenerator generator)
        {
            var persons = contactRepository.GetAllPersons();
            if (persons.Count == 0)
            {
                PrintMessage("Сначала добавьте хотя бы один контакт.");
                return;
            }

            Console.WriteLine("Выберите контакт:");
            foreach (var person in persons)
            {
                Console.WriteLine($"{person.Id}. {person.Name}");
            }

            Console.Write("ID контакта: ");
            if (!int.TryParse(Console.ReadLine(), out var id))
            {
                PrintMessage("Некорректный ID.");
                return;
            }

            var selectedPerson = contactRepository.GetPerson(id);
            if (selectedPerson == null)
            {
                PrintMessage("Контакт не найден.");
                return;
            }

            var eventName = ReadNonEmptyString("Введите событие: ", null);
            if (eventName == null)
            {
                PrintMessage("Операция отменена.");
                return;
            }

            var result = generator.GenerateGreeting(selectedPerson, eventName);
            Console.WriteLine();
            Console.WriteLine("=== Результат ===");
            Console.WriteLine(result);
            WaitForEnter();
        }

        private static void ShowHistoryMenu(ContactRepository contactRepository, GreetingHistory history)
        {
            while (true)
            {
                Console.Clear();
                Console.WriteLine("=== История поздравлений ===");
                Console.WriteLine("1. Показать всю историю");
                Console.WriteLine("2. Показать историю по контакту");
                Console.WriteLine("0. Назад");
                Console.Write("Выберите пункт: ");

                var choice = Console.ReadLine();
                Console.WriteLine();

                switch (choice)
                {
                    case "1":
                        ShowAllHistory(contactRepository, history);
                        break;
                    case "2":
                        ShowPersonHistory(contactRepository, history);
                        break;
                    case "0":
                        return;
                    default:
                        PrintMessage("Неверный пункт меню.");
                        break;
                }
            }
        }

        private static void ShowAllHistory(ContactRepository contactRepository, GreetingHistory history)
        {
            var records = history.GetAllRecords();
            if (records.Count == 0)
            {
                PrintMessage("История пуста.");
                return;
            }

            foreach (var record in records)
            {
                var person = contactRepository.GetPerson(record.PersonId);
                var personName = person?.Name ?? $"ID {record.PersonId}";
                Console.WriteLine($"[{record.SentDate:dd.MM.yyyy HH:mm}] {personName} | {record.EventName}");
                Console.WriteLine(record.GreetingText);
                Console.WriteLine(new string('-', 60));
            }

            WaitForEnter();
        }

        private static void ShowPersonHistory(ContactRepository contactRepository, GreetingHistory history)
        {
            var persons = contactRepository.GetAllPersons();
            if (persons.Count == 0)
            {
                PrintMessage("Контактов нет.");
                return;
            }

            foreach (var person in persons)
            {
                Console.WriteLine($"{person.Id}. {person.Name}");
            }

            Console.Write("Введите ID контакта: ");
            if (!int.TryParse(Console.ReadLine(), out var id))
            {
                PrintMessage("Некорректный ID.");
                return;
            }

            var selectedPerson = contactRepository.GetPerson(id);
            if (selectedPerson == null)
            {
                PrintMessage("Контакт не найден.");
                return;
            }

            var records = history.GetRecordsForPerson(id);
            if (records.Count == 0)
            {
                PrintMessage("У этого контакта история пока пуста.");
                return;
            }

            Console.WriteLine($"История для: {selectedPerson.Name}");
            foreach (var record in records)
            {
                Console.WriteLine($"[{record.SentDate:dd.MM.yyyy HH:mm}] {record.EventName}");
                Console.WriteLine(record.GreetingText);
                Console.WriteLine(new string('-', 60));
            }

            WaitForEnter();
        }

        private static string? ReadNonEmptyString(string prompt, string? defaultValue)
        {
            while (true)
            {
                Console.Write(prompt);
                var input = Console.ReadLine();

                if (string.IsNullOrWhiteSpace(input) && defaultValue != null)
                {
                    return defaultValue;
                }

                if (!string.IsNullOrWhiteSpace(input))
                {
                    return input.Trim();
                }

                Console.WriteLine("Значение не может быть пустым.");
            }
        }

        private static string? ReadGender(string prompt, string? defaultValue)
        {
            while (true)
            {
                Console.Write(prompt);
                var input = Console.ReadLine();

                if (string.IsNullOrWhiteSpace(input) && defaultValue != null)
                {
                    return defaultValue;
                }

                if (string.IsNullOrWhiteSpace(input))
                {
                    Console.WriteLine("Пол не может быть пустым.");
                    continue;
                }

                input = input.Trim();
                if (input.Equals("Male", StringComparison.OrdinalIgnoreCase))
                {
                    return "Male";
                }

                if (input.Equals("Female", StringComparison.OrdinalIgnoreCase))
                {
                    return "Female";
                }

                if (input.Equals("Any", StringComparison.OrdinalIgnoreCase))
                {
                    return "Any";
                }

                Console.WriteLine("Допустимые значения: Male, Female, Any.");
            }
        }

        private static int? ReadAge(string prompt, int? defaultValue)
        {
            while (true)
            {
                Console.Write(prompt);
                var input = Console.ReadLine();

                if (string.IsNullOrWhiteSpace(input) && defaultValue.HasValue)
                {
                    return defaultValue.Value;
                }

                if (!int.TryParse(input, out var age))
                {
                    Console.WriteLine("Возраст должен быть целым числом.");
                    continue;
                }

                if (age < 0 || age > 120)
                {
                    Console.WriteLine("Возраст должен быть в диапазоне от 0 до 120.");
                    continue;
                }

                return age;
            }
        }

        private static void PrintMessage(string message)
        {
            Console.WriteLine();
            Console.WriteLine(message);
            WaitForEnter();
        }

        private static void WaitForEnter()
        {
            Console.WriteLine();
            Console.WriteLine("Нажмите Enter, чтобы продолжить...");
            Console.ReadLine();
        }
    }
}

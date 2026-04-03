using System;
using System.Collections.Generic;
using System.Linq;

public class Person
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Gender { get; set; } = "";
    public int Age { get; set; }
    public List<string> Hobbies { get; set; } = new List<string>();
    public List<int> Friends { get; set; } = new List<int>();
}

public class GreetingTemplate
{
    public int Id { get; set; }
    public string Text { get; set; } = "";
    public string Gender { get; set; } = "Any";
    public int MinAge { get; set; }
    public int MaxAge { get; set; }
    public string HobbyKeyword { get; set; } = "Any";
}

public class GreetingRecord
{
    public int PersonId { get; set; }
    public string EventName { get; set; } = "";
    public string GreetingText { get; set; } = "";
    public DateTime SentDate { get; set; }
}

public class ContactRepository
{
    private readonly List<Person> _persons = new();

    public void AddPerson(Person p) => _persons.Add(p);
    public Person? GetPerson(int id) => _persons.FirstOrDefault(x => x.Id == id);
    public List<Person> GetAllPersons() => _persons;
}

public class TemplateRepository
{
    private readonly List<GreetingTemplate> _templates = new();

    public void AddTemplate(GreetingTemplate t) => _templates.Add(t);
    public List<GreetingTemplate> GetTemplates() => _templates;
}

public class GreetingHistory
{
    private readonly List<GreetingRecord> _records = new();

    public void AddRecord(GreetingRecord r) => _records.Add(r);

    public bool WasUsedForPerson(int personId, string text)
    {
        return _records.Any(r => r.PersonId == personId && r.GreetingText == text);
    }

    public bool WasUsedForFriends(Person p, string text)
    {
        return _records.Any(r => p.Friends.Contains(r.PersonId) && r.GreetingText == text);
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
        var templates = _templateRepository.GetTemplates()
            .Where(t =>
                (t.Gender == "Any" || t.Gender == person.Gender) &&
                person.Age >= t.MinAge &&
                person.Age <= t.MaxAge &&
                (t.HobbyKeyword == "Any" || person.Hobbies.Contains(t.HobbyKeyword)))
            .ToList();

        foreach (var template in templates)
        {
            var text = BuildGreeting(person, template, eventName);

            if (_history.WasUsedForPerson(person.Id, text))
                continue;

            if (_history.WasUsedForFriends(person, text))
                continue;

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

    public string BuildGreeting(Person person, GreetingTemplate template, string eventName)
    {
        return template.Text
            .Replace("{NAME}", person.Name)
            .Replace("{EVENT}", eventName);
    }
}

public class Program
{
    public static void Main()
    {
        var contacts = new ContactRepository();
        var templates = new TemplateRepository();
        var history = new GreetingHistory();

        contacts.AddPerson(new Person
        {
            Id = 1,
            Name = "Алексей",
            Gender = "Male",
            Age = 25,
            Hobbies = new List<string> { "music", "games" },
            Friends = new List<int> { 2 }
        });

        contacts.AddPerson(new Person
        {
            Id = 2,
            Name = "Ирина",
            Gender = "Female",
            Age = 24,
            Hobbies = new List<string> { "books", "music" },
            Friends = new List<int> { 1 }
        });

        templates.AddTemplate(new GreetingTemplate
        {
            Id = 1,
            Text = "Дорогой {NAME}, поздравляю тебя с {EVENT}! Желаю вдохновения и ярких побед!",
            Gender = "Male",
            MinAge = 18,
            MaxAge = 35,
            HobbyKeyword = "music"
        });

        templates.AddTemplate(new GreetingTemplate
        {
            Id = 2,
            Text = "Дорогая {NAME}, поздравляю тебя с {EVENT}! Желаю радости, тепла и новых успехов!",
            Gender = "Female",
            MinAge = 18,
            MaxAge = 35,
            HobbyKeyword = "books"
        });

        templates.AddTemplate(new GreetingTemplate
        {
            Id = 3,
            Text = "{NAME}, поздравляю с {EVENT}! Пусть каждый день приносит счастье и удачу!",
            Gender = "Any",
            MinAge = 18,
            MaxAge = 60,
            HobbyKeyword = "Any"
        });

        var generator = new GreetingGenerator(templates, history);

        var person1 = contacts.GetPerson(1);
        var person2 = contacts.GetPerson(2);

        if (person1 != null)
            Console.WriteLine(generator.GenerateGreeting(person1, "днем рождения"));

        if (person2 != null)
            Console.WriteLine(generator.GenerateGreeting(person2, "днем рождения"));
    }
}
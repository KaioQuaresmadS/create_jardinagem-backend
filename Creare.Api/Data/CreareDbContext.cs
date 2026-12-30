using Creare.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Creare.Api.Data;

public class CreareDbContext(DbContextOptions<CreareDbContext> options) : DbContext(options)
{
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<QuoteRequest> QuoteRequests => Set<QuoteRequest>();
    public DbSet<QuotePhoto> QuotePhotos => Set<QuotePhoto>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<PortfolioItem> PortfolioItems => Set<PortfolioItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Appointment>().HasIndex(item => new { item.ServiceDate, item.StartTime });
        modelBuilder.Entity<Appointment>().HasIndex(item => item.GoogleSubject);
        modelBuilder.Entity<Appointment>().Property(item => item.GoogleSubject).HasMaxLength(255);
        modelBuilder.Entity<Appointment>().Property(item => item.CustomerName).HasMaxLength(120);
        modelBuilder.Entity<Appointment>().Property(item => item.CustomerEmail).HasMaxLength(254);
        modelBuilder.Entity<Appointment>().Property(item => item.Phone).HasMaxLength(30);
        modelBuilder.Entity<Appointment>().Property(item => item.Address).HasMaxLength(300);
        modelBuilder.Entity<Appointment>().Property(item => item.Price).HasPrecision(18, 2);
        modelBuilder.Entity<Appointment>().HasIndex(item => item.PaidAtUtc);
        modelBuilder.Entity<QuoteRequest>().Property(item => item.Description).HasMaxLength(3000);
        modelBuilder.Entity<QuoteRequest>().Property(item => item.ResponseMessage).HasMaxLength(2000);
        modelBuilder.Entity<QuotePhoto>().HasOne(item => item.QuoteRequest)
            .WithMany(item => item.Photos).HasForeignKey(item => item.QuoteRequestId);
        modelBuilder.Entity<Expense>().HasIndex(item => item.Date);
        modelBuilder.Entity<Expense>().Property(item => item.Amount).HasPrecision(18, 2);
        modelBuilder.Entity<Expense>().Property(item => item.Category).HasMaxLength(40);
        modelBuilder.Entity<Expense>().Property(item => item.Description).HasMaxLength(240);
        modelBuilder.Entity<PortfolioItem>().Property(item => item.Title).HasMaxLength(100);
        modelBuilder.Entity<PortfolioItem>().Property(item => item.Category).HasMaxLength(80);
        modelBuilder.Entity<PortfolioItem>().Property(item => item.Description).HasMaxLength(1500);
        modelBuilder.Entity<PortfolioItem>().Property(item => item.PhotoFileName).HasMaxLength(100);
        modelBuilder.Entity<PortfolioItem>().HasIndex(item => item.DisplayOrder);
    }
}

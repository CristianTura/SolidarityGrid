using Microsoft.EntityFrameworkCore;
using SolidarityGrid.Domain.Entities;
using SolidarityGrid.Infrastructure.EntityConfigurations;

namespace SolidarityGrid.Infrastructure.Data
{
    public class AppDbContext : DbContext
    {
        public DbSet<Transaction> Transactions { get; set; } = null!;

        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.ApplyConfiguration(new TransactionConfiguration());
            base.OnModelCreating(modelBuilder);
        }
    }
}